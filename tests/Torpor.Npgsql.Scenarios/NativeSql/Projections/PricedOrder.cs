using Ordering.Domain.Pricing;

namespace Torpor.Npgsql.Scenarios.NativeSql.Projections;

/// <summary>A DTO with a component member, which a single column cannot fill.</summary>
public sealed class PricedOrder
{
    public Money? Total { get; set; }
}
