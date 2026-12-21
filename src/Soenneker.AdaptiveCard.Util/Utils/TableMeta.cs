using System;

namespace Soenneker.AdaptiveCard.Util.Utils;

internal sealed class TableMeta<T>
{
    public required string[] Names { get; init; }
    public required Func<T, object?>[] Getters { get; init; }
}
