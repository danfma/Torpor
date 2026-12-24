using System;
using Torpor.Sessions.Queries;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// One call site with seven optional filters, so 128 command texts (ADR-0042, Decision 6). Every
/// filter is true for every seeded row, so the rows returned do not depend on the chosen filters.
/// </summary>
internal static class OptionalFilters
{
    private static readonly DateTime Horizon = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static SqlFragment Where(FilterCombination filters) =>
        SqlFragment.Where(
            filters.Has(0) ? SqlFragment.Of($"name <> {""}") : SqlFragment.Empty,
            filters.Has(1) ? SqlFragment.Of($"quantity >= {0}") : SqlFragment.Empty,
            filters.Has(2) ? SqlFragment.Of($"quantity <= {1_000_000}") : SqlFragment.Empty,
            filters.Has(3) ? SqlFragment.Of($"unit_price >= {0m}") : SqlFragment.Empty,
            filters.Has(4) ? SqlFragment.Of($"unit_price <= {1_000_000m}") : SqlFragment.Empty,
            filters.Has(5)
                ? SqlFragment.Of($"created_at >= {DateTime.UnixEpoch}")
                : SqlFragment.Empty,
            filters.Has(6) ? SqlFragment.Of($"created_at <= {Horizon}") : SqlFragment.Empty
        );
}
