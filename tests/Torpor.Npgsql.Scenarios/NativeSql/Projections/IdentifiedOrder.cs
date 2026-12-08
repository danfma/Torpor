using Ordering.Domain.Orders;

namespace Torpor.Npgsql.Scenarios.NativeSql.Projections;

/// <summary>
/// A DTO whose member type two converters of the scenario factory claim, so no single column can
/// be read into it.
/// </summary>
public sealed record IdentifiedOrder(OrderId Id);
