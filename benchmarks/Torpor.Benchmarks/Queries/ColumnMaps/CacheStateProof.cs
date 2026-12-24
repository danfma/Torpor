using System;
using Torpor.Sql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// The state of the cache around the measured loop: its texts and, of the 128, those whose map is
/// cached, before and after; and the share of measured operations whose text was cached.
/// </summary>
internal readonly record struct CacheStateProof(
    int CountBefore,
    int CountAfter,
    int CachedBefore,
    int CachedAfter,
    double CachedShare
)
{
    private const int Bound = ColumnMapCache<ColumnMap>.MaxEntries;

    /// <summary>
    /// Fails the run when the cache is not in the state its side claims. A select list that differs
    /// from the query's fails here too: its header replaces a cached entry, which then allocates.
    /// </summary>
    /// <exception cref="InvalidOperationException">The state is another one.</exception>
    public void Require(CacheSide side)
    {
        var held = side == CacheSide.Mix ? Math.Min(Bound, FilterCombination.Count) : Bound;
        var boundFits = side == CacheSide.Mix || Bound < FilterCombination.Count;
        var counts = CountBefore == held && CountAfter == held;
        var cached = CachedBefore == held && CachedAfter == held;

        var share = side switch
        {
            CacheSide.Hit => CachedShare == 1,
            CacheSide.Full => CachedShare == 0,
            _ when held == FilterCombination.Count => CachedShare == 1,
            _ => CachedShare is > 0 and < 1,
        };

        if (!(boundFits && counts && cached && share))
        {
            throw new InvalidOperationException(
                $"The cache is not in the state of side {side}, bound {Bound}: {this}."
            );
        }
    }
}
