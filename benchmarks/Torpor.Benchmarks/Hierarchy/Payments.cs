using System;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>The discriminator values, which the flat rows carry in the same column.</summary>
public static class PaymentKinds
{
    /// <summary>The kind of a <see cref="CardPayment"/>.</summary>
    public const string Card = "card";

    /// <summary>The kind of a <see cref="WirePayment"/>.</summary>
    public const string Wire = "wire";
}

/// <summary>A versioned payment, the abstract root of a table-per-hierarchy mapping (ADR-0034).</summary>
public abstract class Payment
{
    private readonly Guid _id;
    private readonly string _reference;
    private decimal _amount;
    private int _version;

    /// <summary>Initializes a new instance.</summary>
    protected Payment(Guid id, string reference, decimal amount)
    {
        _id = id;
        _reference = reference;
        _amount = amount;
        _version = 1;
    }

    // Used only by hydration.
    private protected Payment() => _reference = "";

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the reference.</summary>
    public string Reference => _reference;

    /// <summary>Gets or sets the amount.</summary>
    public decimal Amount
    {
        get => _amount;
        set => _amount = value;
    }

    /// <summary>Gets the version.</summary>
    public int Version => _version;
}

/// <summary>A card payment: two of the table's columns are its own.</summary>
public sealed class CardPayment : Payment
{
    private readonly string _lastFour;
    private readonly int _installments;

    /// <summary>Initializes a new instance.</summary>
    public CardPayment(Guid id, string reference, decimal amount, string lastFour, int installments)
        : base(id, reference, amount)
    {
        _lastFour = lastFour;
        _installments = installments;
    }

    // Used only by hydration.
    private CardPayment() => _lastFour = "";

    /// <summary>Gets the last four digits of the card.</summary>
    public string LastFour => _lastFour;

    /// <summary>Gets the number of installments.</summary>
    public int Installments => _installments;
}

/// <summary>A wire payment: the sibling whose columns a card row leaves null.</summary>
public sealed class WirePayment : Payment
{
    private readonly string _iban;
    private readonly string _bank;

    /// <summary>Initializes a new instance.</summary>
    public WirePayment(Guid id, string reference, decimal amount, string iban, string bank)
        : base(id, reference, amount)
    {
        _iban = iban;
        _bank = bank;
    }

    // Used only by hydration.
    private WirePayment()
    {
        _iban = "";
        _bank = "";
    }

    /// <summary>Gets the IBAN.</summary>
    public string Iban => _iban;

    /// <summary>Gets the bank.</summary>
    public string Bank => _bank;
}

/// <summary>
/// The control: one flat class over a table as wide as the hierarchy's, the kind and the columns of
/// both subtypes included. Its table holds the same rows as the hierarchy's, so it has a row of
/// each kind.
/// </summary>
public sealed class FlatPayment
{
    private readonly Guid _id;
    private readonly string _kind;
    private readonly string _reference;
    private readonly string? _lastFour;
    private readonly int? _installments;
    private readonly string? _iban;
    private readonly string? _bank;
    private decimal _amount;
    private int _version;

    private FlatPayment(Guid id, string kind, string reference, decimal amount)
    {
        _id = id;
        _kind = kind;
        _reference = reference;
        _amount = amount;
        _version = 1;
    }

    private FlatPayment(
        Guid id,
        string reference,
        decimal amount,
        string lastFour,
        int installments
    )
        : this(id, PaymentKinds.Card, reference, amount)
    {
        _lastFour = lastFour;
        _installments = installments;
    }

    private FlatPayment(Guid id, string reference, decimal amount, string iban, string bank)
        : this(id, PaymentKinds.Wire, reference, amount)
    {
        _iban = iban;
        _bank = bank;
    }

    // Used only by hydration.
    private FlatPayment()
    {
        _kind = "";
        _reference = "";
    }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the kind.</summary>
    public string Kind => _kind;

    /// <summary>Gets the reference.</summary>
    public string Reference => _reference;

    /// <summary>Gets or sets the amount.</summary>
    public decimal Amount
    {
        get => _amount;
        set => _amount = value;
    }

    /// <summary>Gets the last four digits of the card.</summary>
    public string? LastFour => _lastFour;

    /// <summary>Gets the number of installments.</summary>
    public int? Installments => _installments;

    /// <summary>Gets the IBAN.</summary>
    public string? Iban => _iban;

    /// <summary>Gets the bank.</summary>
    public string? Bank => _bank;

    /// <summary>Gets the version.</summary>
    public int Version => _version;

    /// <summary>A new card row, with the columns <see cref="CardPayment"/> writes.</summary>
    public static FlatPayment Card(
        Guid id,
        string reference,
        decimal amount,
        string lastFour,
        int installments
    ) => new(id, reference, amount, lastFour, installments);

    /// <summary>A new wire row, with the columns <see cref="WirePayment"/> writes.</summary>
    public static FlatPayment Wire(
        Guid id,
        string reference,
        decimal amount,
        string iban,
        string bank
    ) => new(id, reference, amount, iban, bank);
}

/// <summary>Maps the root of the hierarchy.</summary>
public sealed class PaymentMapping : ClassMapping<Payment>
{
    /// <summary>Defines the mapping.</summary>
    public PaymentMapping()
    {
        Table("hierarchy_bench_payments");
        Id<Guid>("_id").Column("id");
        Version<int>("_version").Column("version");
        Discriminator<string>("payment_kind");
        Field<string>("_reference").Column("reference");
        Field<decimal>("_amount").Column("amount");
    }
}

/// <summary>Maps <see cref="CardPayment"/>.</summary>
public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
{
    /// <summary>Defines the mapping.</summary>
    public CardPaymentMapping()
    {
        DiscriminatorValue(PaymentKinds.Card);
        Field<string>("_lastFour").Column("last_four");
        Field<int>("_installments").Column("installments");
    }
}

/// <summary>Maps <see cref="WirePayment"/>.</summary>
public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
{
    /// <summary>Defines the mapping.</summary>
    public WirePaymentMapping()
    {
        DiscriminatorValue(PaymentKinds.Wire);
        Field<string>("_iban").Column("iban");
        Field<string>("_bank").Column("bank");
    }
}

/// <summary>Maps <see cref="FlatPayment"/>.</summary>
public sealed class FlatPaymentMapping : ClassMapping<FlatPayment>
{
    /// <summary>Defines the mapping.</summary>
    public FlatPaymentMapping()
    {
        Table("hierarchy_bench_flat");
        Id<Guid>("_id").Column("id");
        Version<int>("_version").Column("version");
        Field<string>("_kind").Column("payment_kind");
        Field<string>("_reference").Column("reference");
        Field<decimal>("_amount").Column("amount");
        Field<string?>("_lastFour").Column("last_four");
        Field<int?>("_installments").Column("installments");
        Field<string?>("_iban").Column("iban");
        Field<string?>("_bank").Column("bank");
    }
}
