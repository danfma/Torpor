using System;
using Torpor.Sessions.Queries;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// The optional filters and the order of a search, composed into fragments: the example of ADR-0042,
/// Decision 1 and of the guide (<c>docs/guide/queries.md</c>).
/// </summary>
internal sealed record OrderSearch(
    string? Status,
    decimal? MinimumTotal,
    Guid[] CustomerIds,
    bool NewestFirst
)
{
    public SqlFragment Filter(Guid tenantId)
    {
        var status = Status is { } wanted
            ? SqlFragment.Of($"o.status = {wanted}")
            : SqlFragment.Empty;

        var total = MinimumTotal is { } minimum
            ? SqlFragment.Of($"o.total_amount >= {minimum}")
            : SqlFragment.Empty;

        var customers =
            CustomerIds.Length > 0
                ? SqlFragment.Of($"o.customer_id = ANY({CustomerIds})")
                : SqlFragment.Empty;

        return SqlFragment.Where(
            SqlFragment.Of($"o.tenant_id = {tenantId}"),
            status,
            total,
            customers
        );
    }

    public SqlFragment Order() =>
        NewestFirst ? SqlFragment.Of($"o.placed_at DESC, o.id") : SqlFragment.Of($"o.number");
}
