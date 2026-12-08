using System;
using System.Collections.Generic;
using System.Data.Common;

namespace Torpor.Benchmarks.Loading;

/// <summary>An order read by hand-written SQL, with the children stitched in by the caller.</summary>
public sealed class OrderRecord
{
    public const string Columns =
        "o.id, o.number, o.status, o.notes, o.placed_at, o.version, o.total_amount, o.total_currency, o.customer_id";

    private OrderRecord(DbDataReader reader, int first)
    {
        Id = reader.GetGuid(first);
        Number = reader.GetString(first + 1);
        Status = reader.GetString(first + 2);
        Notes = reader.IsDBNull(first + 3) ? null : reader.GetString(first + 3);
        PlacedAt = reader.IsDBNull(first + 4)
            ? null
            : reader.GetFieldValue<DateTimeOffset>(first + 4);
        Version = reader.GetInt32(first + 5);
        Amount = reader.GetDecimal(first + 6);
        Currency = reader.GetString(first + 7);
        CustomerId = reader.IsDBNull(first + 8) ? null : reader.GetGuid(first + 8);
    }

    public Guid Id { get; }

    public string Number { get; }

    public string Status { get; }

    public string? Notes { get; }

    public DateTimeOffset? PlacedAt { get; }

    public int Version { get; }

    public decimal Amount { get; }

    public string Currency { get; }

    public Guid? CustomerId { get; }

    public List<LineRecord> Lines { get; } = [];

    public static OrderRecord Read(DbDataReader reader, int first = 0) => new(reader, first);
}

/// <summary>An order line read by hand-written SQL.</summary>
public sealed class LineRecord
{
    public const string Columns = "l.id, l.description, l.quantity, l.order_id";

    private LineRecord(DbDataReader reader, int first)
    {
        Id = reader.GetGuid(first);
        Description = reader.GetString(first + 1);
        Quantity = reader.GetInt32(first + 2);
        OrderId = reader.GetGuid(first + 3);
    }

    public Guid Id { get; }

    public string Description { get; }

    public int Quantity { get; }

    public Guid OrderId { get; }

    public static LineRecord Read(DbDataReader reader, int first = 0) => new(reader, first);
}

/// <summary>A customer read by hand-written SQL.</summary>
public sealed class CustomerRecord
{
    public const string Columns = "c.id, c.name";

    private CustomerRecord(DbDataReader reader, int first)
    {
        Id = reader.GetGuid(first);
        Name = reader.GetString(first + 1);
    }

    public Guid Id { get; }

    public string Name { get; }

    public static CustomerRecord Read(DbDataReader reader, int first = 0) => new(reader, first);
}
