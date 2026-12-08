using System;
using Ordering.Domain.Orders;

namespace Torpor.Npgsql.Scenarios.NativeSql.Projections;

/// <summary>
/// A DTO of the order list: value objects and a converted enum through the constructor, a nullable
/// member, an optional parameter, and a settable member a query may leave out.
/// </summary>
public sealed record OrderSummary(
    Guid Id,
    OrderNumber Number,
    OrderStatus Status,
    string? Notes,
    DateTimeOffset? PlacedAt,
    decimal TotalAmount,
    string Channel = OrderSummary.DefaultChannel
)
{
    /// <summary>The channel of a result without a <c>channel</c> column.</summary>
    public const string DefaultChannel = "web";

    /// <summary>The value a result without a <c>lines</c> column leaves in place.</summary>
    public const long UnknownLines = -1;

    public long Lines { get; set; } = UnknownLines;
}
