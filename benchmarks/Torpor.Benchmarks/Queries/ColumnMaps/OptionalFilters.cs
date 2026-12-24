using System;
using Torpor.Sessions.Queries;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// One call site with seven optional filters, so 128 command texts (ADR-0042, Decision 6). Every
/// filter is true for every seeded row, so the rows returned do not depend on the chosen filters.
/// </summary>
internal static class OptionalFilters
{
    public const int Combinations = 128;

    public static SqlFragment Where(int mask) =>
        SqlFragment.Where(
            (mask & 1) != 0 ? SqlFragment.Of($"name <> {""}") : SqlFragment.Empty,
            (mask & 2) != 0 ? SqlFragment.Of($"quantity >= {0}") : SqlFragment.Empty,
            (mask & 4) != 0 ? SqlFragment.Of($"quantity <= {1_000_000}") : SqlFragment.Empty,
            (mask & 8) != 0 ? SqlFragment.Of($"unit_price >= {0m}") : SqlFragment.Empty,
            (mask & 16) != 0 ? SqlFragment.Of($"unit_price <= {1_000_000m}") : SqlFragment.Empty,
            (mask & 32) != 0
                ? SqlFragment.Of($"created_at >= {DateTime.UnixEpoch}")
                : SqlFragment.Empty,
            (mask & 64) != 0 ? SqlFragment.Of($"created_at <= {Horizon}") : SqlFragment.Empty
        );

    private static readonly DateTime Horizon = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);
}
