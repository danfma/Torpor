using System;

namespace Ordering.Dapper.Orders;

/// <summary>
/// One row of <c>orders</c> as Dapper reads it: provider types only, so neither Dapper nor
/// Dapper.AOT needs a type handler. <see cref="OrderRestoration"/> turns it into an order.
/// <see cref="PlacedAt"/> is a UTC <see cref="DateTime"/> because that is the type Npgsql reports
/// for <c>timestamptz</c>, and Dapper.AOT does not convert it to <see cref="DateTimeOffset"/>.
/// </summary>
public sealed class OrderRow
{
    public Guid Id { get; set; }

    public string Number { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public DateTime? PlacedAt { get; set; }

    public int Version { get; set; }

    public decimal TotalAmount { get; set; }

    public string TotalCurrency { get; set; } = string.Empty;
}
