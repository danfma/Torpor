using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// Tells whether a text's column map is cached by what taking it allocates: a hit allocates
/// nothing, and resolving a header allocates.
/// </summary>
internal static class CacheState
{
    public static bool[] CachedTexts(
        Action<string, DbDataReader> columnMaps,
        IReadOnlyList<string> texts,
        DbDataReader header
    ) => texts.Select(text => IsCached(columnMaps, text, header)).ToArray();

    private static bool IsCached(
        Action<string, DbDataReader> columnMaps,
        string text,
        DbDataReader header
    )
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        columnMaps(text, header);

        return GC.GetAllocatedBytesForCurrentThread() == before;
    }
}
