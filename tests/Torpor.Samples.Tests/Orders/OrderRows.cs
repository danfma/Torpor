using System;

namespace Torpor.Samples.Tests.Orders;

/// <summary>Rows with the columns of the generated order hydrator.</summary>
internal static class OrderRows
{
    public static RowReader Single(Guid id, string status, string? notes, DateTimeOffset? placedAt)
    {
        var reader = new RowReader(Columns(id, status, notes, placedAt));

        reader.Read();

        return reader;
    }

    /// <summary>The columns of one order row, for a reader that is not positioned yet.</summary>
    public static (string Name, object? Value)[] Columns(
        Guid id,
        string status,
        string? notes,
        DateTimeOffset? placedAt,
        Guid? customerId = null
    ) =>
        [
            ("id", id),
            ("number", "2026-0001"),
            ("status", status),
            ("notes", notes),
            ("placed_at", placedAt),
            ("version", 3),
            ("total_amount", 10.5m),
            ("total_currency", "brl"),
            ("customer_id", customerId),
        ];
}
