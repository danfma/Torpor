using System;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>The five-column entity of the column map cache measurement (ADR-0042, slice 2).</summary>
public sealed class NarrowItem
{
    private readonly Guid _id = Guid.Empty;
    private readonly string _name = "";
    private readonly int _quantity = -1;
    private readonly decimal _unitPrice = 0m;
    private readonly DateTime _createdAt = DateTime.UnixEpoch;

    // Used only by hydration, which writes every mapped field.
    private NarrowItem() { }

    public Guid Id => _id;

    public override string ToString() => $"{_name} {_quantity} {_unitPrice} {_createdAt:O}";
}

/// <summary>Maps <see cref="NarrowItem"/>.</summary>
public sealed class NarrowItemMapping : ClassMapping<NarrowItem>
{
    public NarrowItemMapping()
    {
        Table("cmc_narrow_items");
        Id<Guid>("_id");
        Field<string>("_name");
        Field<int>("_quantity");
        Field<decimal>("_unitPrice");
        Field<DateTime>("_createdAt");
    }
}

/// <summary>The five-member projection of the column map cache measurement.</summary>
public sealed record ItemSummary(
    Guid Id,
    string Name,
    int Quantity,
    decimal UnitPrice,
    DateTime CreatedAt
);
