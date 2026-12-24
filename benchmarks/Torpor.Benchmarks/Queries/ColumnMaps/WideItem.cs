using System;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>The twenty-five-column entity of the column map cache measurement (ADR-0042, slice 2).</summary>
public sealed class WideItem
{
    private readonly Guid _id = Guid.Empty;
    private readonly string _name = "";
    private readonly string _code = "";
    private readonly string _description = "";
    private readonly string _category = "";
    private readonly string _status = "";
    private readonly int _quantity = -1;
    private readonly int _reservedQuantity = -1;
    private readonly int _reorderLevel = -1;
    private readonly int _revision = -1;
    private readonly int _priority = -1;
    private readonly decimal _unitPrice = 0m;
    private readonly decimal _unitCost = 0m;
    private readonly decimal _discountRate = 0m;
    private readonly decimal _taxRate = 0m;
    private readonly decimal _weight = 0m;
    private readonly DateTime _createdAt = DateTime.UnixEpoch;
    private readonly DateTime _updatedAt = DateTime.UnixEpoch;
    private readonly DateTime _publishedAt = DateTime.UnixEpoch;
    private readonly DateTime _expiresAt = DateTime.UnixEpoch;
    private readonly DateTime _reviewedAt = DateTime.UnixEpoch;
    private readonly bool _isActive = true;
    private readonly bool _isTaxable = true;
    private readonly bool _isArchived = true;
    private readonly bool _isFeatured = true;

    // Used only by hydration, which writes every mapped field.
    private WideItem() { }

    public Guid Id => _id;

    public override string ToString() =>
        $"{_name} {_code} {_description} {_category} {_status} {_quantity} {_reservedQuantity} {_reorderLevel} {_revision} {_priority} {_unitPrice} {_unitCost} {_discountRate} {_taxRate} {_weight} {_createdAt} {_updatedAt} {_publishedAt} {_expiresAt} {_reviewedAt} {_isActive} {_isTaxable} {_isArchived} {_isFeatured}";
}

/// <summary>Maps <see cref="WideItem"/>.</summary>
public sealed class WideItemMapping : ClassMapping<WideItem>
{
    public WideItemMapping()
    {
        Table("cmc_wide_items");
        Id<Guid>("_id");
        Field<string>("_name");
        Field<string>("_code");
        Field<string>("_description");
        Field<string>("_category");
        Field<string>("_status");
        Field<int>("_quantity");
        Field<int>("_reservedQuantity");
        Field<int>("_reorderLevel");
        Field<int>("_revision");
        Field<int>("_priority");
        Field<decimal>("_unitPrice");
        Field<decimal>("_unitCost");
        Field<decimal>("_discountRate");
        Field<decimal>("_taxRate");
        Field<decimal>("_weight");
        Field<DateTime>("_createdAt");
        Field<DateTime>("_updatedAt");
        Field<DateTime>("_publishedAt");
        Field<DateTime>("_expiresAt");
        Field<DateTime>("_reviewedAt");
        Field<bool>("_isActive");
        Field<bool>("_isTaxable");
        Field<bool>("_isArchived");
        Field<bool>("_isFeatured");
    }
}
