using System.Diagnostics.CodeAnalysis;
using System;
using System.Linq.Expressions;
using System.Reflection;

namespace Soenneker.AdaptiveCard.Util.Utils;

/// <summary>
/// Per-T table metadata cache: properties + compiled getters.
/// Eliminates PropertyInfo.GetValue reflection calls in the hot loop.
/// </summary>
internal static class TableCache<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>
{
    public static readonly TableMeta<T> Meta = Create();

    private static TableMeta<T> Create()
    {
        PropertyInfo[] props = typeof(T).GetProperties(BindingFlags.Instance | BindingFlags.Public);

        int count = 0;
        foreach (PropertyInfo property in props)
        {
            Type type = property.PropertyType;
            if (property.GetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0
                && !type.IsByRef && !type.IsByRefLike && !type.IsPointer && !type.IsFunctionPointer)
                props[count++] = property;
        }

        ParameterExpression? param = null;
        var getters = new Func<T, object?>[count];
        var names = new string[count];
        for (int i = 0; i < count; i++)
        {
            PropertyInfo property = props[i];
            names[i] = property.Name;
            if (!typeof(T).IsValueType && BindGetter(property) is { } getter)
            {
                getters[i] = getter;
                continue;
            }

            param ??= Expression.Parameter(typeof(T), "x");
            MemberExpression access = Expression.Property(param, property);
            Expression body = property.PropertyType.IsValueType
                ? Expression.Call(access, typeof(object).GetMethod(nameof(ToString))!)
                : access;
            getters[i] = Expression.Lambda<Func<T, object?>>(body, param).Compile();
        }

        return new TableMeta<T> { Names = names, Getters = getters };
    }

    // Bind common property shapes directly without compiling an expression for each column.
    private static Func<T, object?>? BindGetter(PropertyInfo property)
    {
        Type type = property.PropertyType;
        MethodInfo getter = property.GetMethod!;
        if (!type.IsValueType)
            return getter.CreateDelegate<Func<T, object?>>();

        return type == typeof(int) ? Format<int>(getter)
            : type == typeof(long) ? Format<long>(getter)
            : type == typeof(bool) ? Format<bool>(getter)
            : type == typeof(decimal) ? Format<decimal>(getter)
            : type == typeof(double) ? Format<double>(getter)
            : type == typeof(Guid) ? Format<Guid>(getter)
            : type == typeof(DateTime) ? Format<DateTime>(getter)
            : type == typeof(DateTimeOffset) ? Format<DateTimeOffset>(getter)
            : null;
    }

    private static Func<T, object?> Format<TValue>(MethodInfo getter) where TValue : struct
    {
        Func<T, TValue> read = getter.CreateDelegate<Func<T, TValue>>();
        return item => read(item).ToString();
    }
}
