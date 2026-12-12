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

        props = Array.FindAll(props, static p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0
            && !p.PropertyType.IsByRef && !p.PropertyType.IsByRefLike && !p.PropertyType.IsPointer && !p.PropertyType.IsFunctionPointer);

        ParameterExpression param = Expression.Parameter(typeof(T), "x");
        var getters = new Func<T, object?>[props.Length];

        for (int i = 0; i < props.Length; i++)
        {
            PropertyInfo p = props[i];
            MemberExpression propAccess = Expression.Property(param, p);

            UnaryExpression box = Expression.Convert(propAccess, typeof(object));
            getters[i] = Expression.Lambda<Func<T, object?>>(box, param)
                                   .Compile();
        }

        return new TableMeta<T>
        {
            Properties = props,
            Getters = getters
        };
    }
}
