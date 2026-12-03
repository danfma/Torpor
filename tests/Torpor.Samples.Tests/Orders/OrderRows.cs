using System;
using System.Data.Common;

namespace Torpor.Samples.Tests.Orders;

/// <summary>One row with the columns of the generated order hydrator, positioned on the row.</summary>
internal static class OrderRows
{
    public static DbDataReader Single(
        Guid id,
        string status,
        string? notes,
        DateTimeOffset? placedAt
    )
    {
        var reader = new RowReader([
            ("id", id),
            ("number", "2026-0001"),
            ("status", status),
            ("notes", notes),
            ("placed_at", placedAt),
            ("version", 3),
            ("total_amount", 10.5m),
            ("total_currency", "brl"),
        ]);

        reader.Read();

        return reader;
    }
}
