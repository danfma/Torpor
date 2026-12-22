using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Collections.Elements;

/// <summary>A value object with one row per value in a child table, or one item of a <c>jsonb</c> array.</summary>
public readonly record struct Allocation(string AccountCode, int Cents, string? Note);

/// <summary>A versioned invoice that owns no collection: the control.</summary>
public sealed class PlainInvoice
{
    private readonly Guid _id;
    private readonly string _number;
    private int _version;

    /// <summary>Initializes a new instance.</summary>
    public PlainInvoice(Guid id, string number)
    {
        _id = id;
        _number = number;
        _version = 1;
    }

    // Used only by hydration.
    private PlainInvoice() => _number = "";

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the invoice number.</summary>
    public string Number => _number;

    /// <summary>Gets the version.</summary>
    public int Version => _version;
}

/// <summary>A versioned invoice whose allocations are an element collection (ADR-0036).</summary>
public sealed class BagInvoice
{
    private readonly Guid _id;
    private readonly string _number;
    private readonly IList<Allocation> _allocations;
    private int _version;

    /// <summary>Initializes a new instance.</summary>
    public BagInvoice(Guid id, string number, IList<Allocation> allocations)
    {
        _id = id;
        _number = number;
        _allocations = allocations;
        _version = 1;
    }

    // Used only by hydration.
    private BagInvoice()
    {
        _number = "";
        _allocations = [];
    }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the invoice number.</summary>
    public string Number => _number;

    /// <summary>Gets the version.</summary>
    public int Version => _version;

    /// <summary>Gets the allocations.</summary>
    public IList<Allocation> Allocations => _allocations;
}

/// <summary>A versioned invoice whose allocations are one <c>jsonb</c> array (ADR-0027).</summary>
public sealed class DocumentInvoice
{
    private readonly Guid _id;
    private readonly string _number;
    private readonly IList<Allocation> _allocations;
    private int _version;

    /// <summary>Initializes a new instance.</summary>
    public DocumentInvoice(Guid id, string number, IList<Allocation> allocations)
    {
        _id = id;
        _number = number;
        _allocations = allocations;
        _version = 1;
    }

    // Used only by hydration.
    private DocumentInvoice()
    {
        _number = "";
        _allocations = [];
    }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the invoice number.</summary>
    public string Number => _number;

    /// <summary>Gets the version.</summary>
    public int Version => _version;

    /// <summary>Gets the allocations.</summary>
    public IList<Allocation> Allocations => _allocations;
}

/// <summary>Maps <see cref="PlainInvoice"/>.</summary>
public sealed class PlainInvoiceMapping : ClassMapping<PlainInvoice>
{
    /// <summary>Defines the mapping.</summary>
    public PlainInvoiceMapping()
    {
        Table("element_bench_plain");
        Id<Guid>("_id");
        Version<int>("_version");
        Field<string>("_number");
    }
}

/// <summary>Maps <see cref="BagInvoice"/> and its child table.</summary>
public sealed class BagInvoiceMapping : ClassMapping<BagInvoice>
{
    /// <summary>Defines the mapping.</summary>
    public BagInvoiceMapping()
    {
        Table("element_bench_bag");
        Id<Guid>("_id");
        Version<int>("_version");
        Field<string>("_number");

        Bag<Allocation>("_allocations")
            .Table("element_bench_bag_allocations")
            .Key("invoice_id")
            .Component(allocation =>
            {
                allocation.Property(value => value.AccountCode).Column("account_code");
                allocation.Property(value => value.Cents).Column("cents");
                allocation.Property(value => value.Note).Column("note");
            });
    }
}

/// <summary>Maps <see cref="DocumentInvoice"/>.</summary>
public sealed class DocumentInvoiceMapping : ClassMapping<DocumentInvoice>
{
    /// <summary>Defines the mapping.</summary>
    public DocumentInvoiceMapping()
    {
        Table("element_bench_document");
        Id<Guid>("_id");
        Version<int>("_version");
        Field<string>("_number");

        Field<IList<Allocation>>("_allocations")
            .AsJsonb(InvoiceJsonContext.Default.IListAllocation);
    }
}

/// <summary>Source-generated JSON metadata for the allocations of <see cref="DocumentInvoice"/>.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IList<Allocation>))]
public sealed partial class InvoiceJsonContext : JsonSerializerContext;
