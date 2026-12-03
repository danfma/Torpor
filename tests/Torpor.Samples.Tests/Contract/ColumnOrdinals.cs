using System.Collections.Generic;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Contract;

internal static class ColumnOrdinals
{
    /// <summary>The ordinals of a set, ascending and comma-separated, for string assertions.</summary>
    public static string Of(ColumnSet columns)
    {
        var ordinals = new List<int>();

        foreach (var ordinal in columns)
        {
            ordinals.Add(ordinal);
        }

        return string.Join(",", ordinals);
    }
}
