using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Inheritance;

internal enum PaymentKind
{
    Card,
    CreditCard,
    Wire,
}

internal abstract class Payment(Guid id, decimal amount, int version = 1)
{
    public Guid Id { get; set; } = id;

    public decimal Amount { get; set; } = amount;

    public int Version { get; set; } = version;
}

internal class CardPayment(Guid id, decimal amount, string lastFour, int version = 1)
    : Payment(id, amount, version)
{
    public string LastFour { get; set; } = lastFour;
}

internal sealed class CreditCardPayment(
    Guid id,
    decimal amount,
    string lastFour,
    int installments,
    int version = 1
) : CardPayment(id, amount, lastFour, version)
{
    public int Installments { get; set; } = installments;
}

internal sealed class WirePayment(Guid id, decimal amount, string iban, int version = 1)
    : Payment(id, amount, version)
{
    public string Iban { get; set; } = iban;
}

internal sealed class CryptoPayment(Guid id, decimal amount, string wallet, int version = 1)
    : CardPayment(id, amount, "0000", version)
{
    public string Wallet { get; set; } = wallet;
}

internal readonly record struct PaymentSnapshot(
    byte TypeTag,
    decimal Amount,
    string? S0LastFour,
    string? S1LastFour,
    int S1Installments,
    string? S2Iban
);

internal static class PaymentDiscriminator
{
    public const byte CardTag = 0;
    public const byte CreditCardTag = 1;
    public const byte WireTag = 2;

    public static string NameOf(PaymentKind kind) =>
        kind switch
        {
            PaymentKind.Card => "card",
            PaymentKind.CreditCard => "credit_card",
            PaymentKind.Wire => "wire",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown payment kind."),
        };

    public static PaymentKind Parse(string value) =>
        value switch
        {
            "card" => PaymentKind.Card,
            "credit_card" => PaymentKind.CreditCard,
            "wire" => PaymentKind.Wire,
            _ => throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Unknown payment kind."
            ),
        };
}

internal sealed class PaymentPersistence : IEntityPersistence<Payment, Guid, PaymentSnapshot>
{
    public const int IdOrdinal = 0;
    public const int AmountOrdinal = 1;
    public const int VersionOrdinal = 2;
    public const int DiscriminatorOrdinal = 3;
    public const int LastFourOrdinal = 4;
    public const int InstallmentsOrdinal = 5;
    public const int IbanOrdinal = 6;

    private static readonly EntityShape EntityShapeValue = EntityShape.Create(
        TableName.From("billing", "payments"),
        ["id", "amount", "version", "payment_kind", "last_four", "installments", "iban"],
        ["id"],
        versionColumn: "version",
        tenantColumn: null,
        tenantProviderType: null,
        versionGenerated: false,
        mutable: true,
        rootColumnCount: 3,
        discriminatorOrdinal: 3
    );

    private static readonly IReadOnlyList<ColumnDefinition> Definitions =
    [
        new("id", typeof(Guid), isNullable: false),
        new("amount", typeof(decimal), isNullable: false),
        new("version", typeof(int), isNullable: false),
        new("payment_kind", typeof(string), isNullable: false),
        new("last_four", typeof(string), isNullable: false),
        new("installments", typeof(int), isNullable: false),
        new("iban", typeof(string), isNullable: false),
    ];

    public static EntityShape Shape => EntityShapeValue;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => Definitions;

    public static EntityAssociations Associations => EntityAssociations.None;

    public static int ConcreteTypeCount => 3;

    public static byte TypeTagOf(Payment entity) =>
        entity switch
        {
            CreditCardPayment => PaymentDiscriminator.CreditCardTag,
            WirePayment => PaymentDiscriminator.WireTag,
            CardPayment exact when exact.GetType() == typeof(CardPayment) =>
                PaymentDiscriminator.CardTag,
            _ => throw new InvalidOperationException(
                $"Unmapped CLR subtype '{entity.GetType().FullName}' of '{typeof(Payment).FullName}'."
            ),
        };

    public static bool IsInstanceOfTag(Payment entity, byte expectedTag) =>
        expectedTag switch
        {
            PaymentDiscriminator.CardTag => entity.GetType() == typeof(CardPayment),
            PaymentDiscriminator.CreditCardTag => entity is CreditCardPayment,
            PaymentDiscriminator.WireTag => entity is WirePayment,
            _ => false,
        };

    public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
        typeTag switch
        {
            PaymentDiscriminator.CardTag => default(ColumnSet)
                .With(AmountOrdinal)
                .With(LastFourOrdinal),
            PaymentDiscriminator.CreditCardTag => default(ColumnSet)
                .With(AmountOrdinal)
                .With(LastFourOrdinal)
                .With(InstallmentsOrdinal),
            PaymentDiscriminator.WireTag => default(ColumnSet)
                .With(AmountOrdinal)
                .With(IbanOrdinal),
            _ => throw new ArgumentOutOfRangeException(
                nameof(typeTag),
                typeTag,
                "Unknown type tag."
            ),
        };

    public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

    public static void VerifyTypeTag<TColumns>(
        DbDataReader reader,
        TColumns columns,
        Guid id,
        byte expectedTag,
        Type expectedType
    )
        where TColumns : struct, IColumnMap
    {
        var discCol = columns[DiscriminatorOrdinal];

        if (reader.IsDBNull(discCol))
        {
            throw new WrongClassException(typeof(Payment), expectedType, id, null);
        }

        var actual = reader.GetString(discCol);

        if (!string.Equals(actual, ExpectedDiscriminator(expectedTag), StringComparison.Ordinal))
        {
            throw new WrongClassException(typeof(Payment), expectedType, id, actual);
        }
    }

    public static bool SupportsUpdateSlicesFor(byte typeTag) =>
        typeTag <= PaymentDiscriminator.WireTag;

    public static ColumnSliceLease BindUpdateSlicesFor(
        byte typeTag,
        ReadOnlySpan<Payment> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    )
    {
        var count = entities.Length;
        var rentals = new ColumnSliceRentals(sliceCount: 6, rowCount: count);
        var amounts = rentals.Rent<decimal>(count);
        var texts = rentals.Rent<string>(count);
        var installments = rentals.Rent<int>(count);
        var nextVersions = rentals.Rent<int>(count);
        var ids = rentals.Rent<Guid>(count);
        var versions = rentals.Rent<int>(count);

        for (var i = 0; i < count; i++)
        {
            var entity = entities[i];

            if (!IsInstanceOfTag(entity, typeTag))
            {
                throw new InvalidOperationException(
                    $"Entity '{entity.GetType().Name}' does not match type tag {typeTag}."
                );
            }

            amounts[i] = entity.Amount;
            texts[i] = entity is WirePayment wire ? wire.Iban : ((CardPayment)entity).LastFour;
            installments[i] = entity is CreditCardPayment credit ? credit.Installments : 0;
            nextVersions[i] = entity.Version + 1;
            ids[i] = entity.Id;
            versions[i] = entity.Version;
        }

        binder.AddSlice(parameters, new ArraySegment<decimal>(amounts, 0, count));
        binder.AddSlice(parameters, new ArraySegment<string>(texts, 0, count));

        if (typeTag == PaymentDiscriminator.CreditCardTag)
        {
            binder.AddSlice(parameters, new ArraySegment<int>(installments, 0, count));
        }

        binder.AddSlice(parameters, new ArraySegment<int>(nextVersions, 0, count));
        binder.AddSlice(parameters, new ArraySegment<Guid>(ids, 0, count));
        binder.AddSlice(parameters, new ArraySegment<int>(versions, 0, count));

        return rentals.BuildLease();
    }

    public static void EnsureTenant(
        Payment entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(Payment entity, Guid tenant) { }

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[IdOrdinal]);

    public static Payment Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
        where TColumns : struct, IColumnMap
    {
        var discCol = columns[DiscriminatorOrdinal];

        if (reader.IsDBNull(discCol))
        {
            throw new WrongClassException(typeof(Payment), expectedType: null, id, null);
        }

        var kind = reader.GetString(discCol);
        var amount = reader.GetDecimal(columns[AmountOrdinal]);
        var version = reader.GetInt32(columns[VersionOrdinal]);

        return kind switch
        {
            "card" => new CardPayment(
                id,
                amount,
                reader.GetString(columns[LastFourOrdinal]),
                version
            ),
            "credit_card" => new CreditCardPayment(
                id,
                amount,
                reader.GetString(columns[LastFourOrdinal]),
                reader.GetInt32(columns[InstallmentsOrdinal]),
                version
            ),
            "wire" => new WirePayment(id, amount, reader.GetString(columns[IbanOrdinal]), version),
            _ => throw new WrongClassException(typeof(Payment), expectedType: null, id, kind),
        };
    }

    public static void Refresh<TColumns>(Payment entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        var tag = TypeTagOf(entity);
        var discCol = columns[DiscriminatorOrdinal];

        if (reader.IsDBNull(discCol))
        {
            throw new WrongClassException(typeof(Payment), entity.GetType(), entity.Id, null);
        }

        var actual = reader.GetString(discCol);
        var expected = ExpectedDiscriminator(tag);

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new WrongClassException(typeof(Payment), entity.GetType(), entity.Id, actual);
        }

        entity.Amount = reader.GetDecimal(columns[AmountOrdinal]);
        entity.Version = reader.GetInt32(columns[VersionOrdinal]);

        switch (entity)
        {
            case CreditCardPayment cc:
                cc.LastFour = reader.GetString(columns[LastFourOrdinal]);
                cc.Installments = reader.GetInt32(columns[InstallmentsOrdinal]);

                break;
            case WirePayment wire:
                wire.Iban = reader.GetString(columns[IbanOrdinal]);

                break;
            case CardPayment card:
                card.LastFour = reader.GetString(columns[LastFourOrdinal]);

                break;
        }
    }

    public static void RefreshVersion<TColumns>(
        Payment entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version = reader.GetInt32(columns[VersionOrdinal]);

    public static PaymentSnapshot Capture(Payment entity)
    {
        var tag = TypeTagOf(entity);

        return entity switch
        {
            CreditCardPayment cc => new PaymentSnapshot(
                tag,
                cc.Amount,
                null,
                cc.LastFour,
                cc.Installments,
                null
            ),
            WirePayment wire => new PaymentSnapshot(tag, wire.Amount, null, null, 0, wire.Iban),
            CardPayment card => new PaymentSnapshot(tag, card.Amount, card.LastFour, null, 0, null),
            _ => throw new InvalidOperationException("Unmapped subtype."),
        };
    }

    public static Guid IdOf(Payment entity) => entity.Id;

    public static ColumnSet Changes(Payment entity, in PaymentSnapshot snapshot)
    {
        var tag = TypeTagOf(entity);

        if (tag != snapshot.TypeTag)
        {
            throw new InvalidOperationException(
                $"Snapshot tag {snapshot.TypeTag} does not match entity tag {tag}."
            );
        }

        var changes = default(ColumnSet);

        if (entity.Amount != snapshot.Amount)
        {
            changes = changes.With(AmountOrdinal);
        }

        switch (entity)
        {
            case CreditCardPayment cc:
                if (!string.Equals(cc.LastFour, snapshot.S1LastFour, StringComparison.Ordinal))
                {
                    changes = changes.With(LastFourOrdinal);
                }

                if (cc.Installments != snapshot.S1Installments)
                {
                    changes = changes.With(InstallmentsOrdinal);
                }

                break;
            case WirePayment wire:
                if (!string.Equals(wire.Iban, snapshot.S2Iban, StringComparison.Ordinal))
                {
                    changes = changes.With(IbanOrdinal);
                }

                break;
            case CardPayment card:
                if (!string.Equals(card.LastFour, snapshot.S0LastFour, StringComparison.Ordinal))
                {
                    changes = changes.With(LastFourOrdinal);
                }

                break;
        }

        return changes;
    }

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(Payment entity, ParameterSink sink) =>
        BindInsertFor(TypeTagOf(entity), entity, sink);

    public static void BindInsertFor(byte typeTag, Payment entity, ParameterSink sink)
    {
        if (!IsInstanceOfTag(entity, typeTag))
        {
            throw new InvalidOperationException(
                $"Entity '{entity.GetType().Name}' does not match type tag {typeTag}."
            );
        }

        sink.Add(entity.Id);
        sink.Add(entity.Amount);
        sink.Add(entity.Version);
        sink.Add(ExpectedDiscriminator(typeTag));

        switch (typeTag)
        {
            case PaymentDiscriminator.CardTag:
                sink.Add(((CardPayment)entity).LastFour);

                break;
            case PaymentDiscriminator.CreditCardTag:
                var cc = (CreditCardPayment)entity;

                sink.Add(cc.LastFour);
                sink.Add(cc.Installments);

                break;
            case PaymentDiscriminator.WireTag:
                sink.Add(((WirePayment)entity).Iban);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(typeTag), typeTag, "Unknown tag.");
        }
    }

    public static void BindUpdate(
        Payment entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        var tag = TypeTagOf(entity);
        var allowed = UpdatableColumnsFor(tag);

        foreach (var ordinal in changes)
        {
            if (!allowed.Contains(ordinal))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(changes),
                    ordinal,
                    $"Column {ordinal} does not belong to type tag {tag}."
                );
            }

            switch (ordinal)
            {
                case AmountOrdinal:
                    sink.Add(entity.Amount);

                    break;
                case LastFourOrdinal:
                    sink.Add(((CardPayment)entity).LastFour);

                    break;
                case InstallmentsOrdinal:
                    sink.Add(((CreditCardPayment)entity).Installments);

                    break;
                case IbanOrdinal:
                    sink.Add(((WirePayment)entity).Iban);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(changes), ordinal, "Unexpected.");
            }
        }

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version + 1);
        }

        sink.Add(entity.Id);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version);
        }
    }

    public static void BindVersion(Payment entity, ParameterSink sink) => sink.Add(entity.Version);

    public static bool MatchesRowVersion<TColumns>(
        Payment entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        reader.GetInt32(columns[VersionOrdinal]) == entity.Version;

    public static void AdvanceVersion(Payment entity) => entity.Version++;

    public static void AcceptGeneratedVersion(Payment entity, uint version) { }

    public static void AcceptInsertedVersion(Payment entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        Payment entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Payment entity, CollectionCascade cascade) { }

    public static void Verify() { }

    private static string ExpectedDiscriminator(byte tag) =>
        tag switch
        {
            PaymentDiscriminator.CardTag => "card",
            PaymentDiscriminator.CreditCardTag => "credit_card",
            PaymentDiscriminator.WireTag => "wire",
            _ => throw new ArgumentOutOfRangeException(nameof(tag), tag, "Unknown tag."),
        };
}

// String-keyed tenant-scoped TPH hierarchy for testing collation collisions and tenant precedence.
internal abstract class ScopedVoucher(string code, Guid tenantId, decimal amount, int version = 1)
{
    public string Code { get; set; } = code;

    public Guid TenantId { get; set; } = tenantId;

    public decimal Amount { get; set; } = amount;

    public int Version { get; set; } = version;
}

internal sealed class GiftVoucher(
    string code,
    Guid tenantId,
    decimal amount,
    string recipient,
    int version = 1
) : ScopedVoucher(code, tenantId, amount, version)
{
    public string Recipient { get; set; } = recipient;
}

internal sealed class PromoVoucher(
    string code,
    Guid tenantId,
    decimal amount,
    string campaign,
    int version = 1
) : ScopedVoucher(code, tenantId, amount, version)
{
    public string Campaign { get; set; } = campaign;
}

internal readonly record struct ScopedVoucherSnapshot(
    byte TypeTag,
    decimal Amount,
    string? S0Recipient,
    string? S1Campaign
);

internal sealed class ScopedVoucherPersistence
    : IEntityPersistence<ScopedVoucher, string, ScopedVoucherSnapshot>
{
    public const int CodeOrdinal = 0;
    public const int TenantOrdinal = 1;
    public const int AmountOrdinal = 2;
    public const int VersionOrdinal = 3;
    public const int DiscriminatorOrdinal = 4;
    public const int RecipientOrdinal = 5;
    public const int CampaignOrdinal = 6;

    private static readonly EntityShape ShapeValue = EntityShape.Create(
        TableName.From("billing", "vouchers"),
        ["code", "tenant_id", "amount", "version", "voucher_kind", "recipient", "campaign"],
        ["code"],
        versionColumn: "version",
        tenantColumn: "tenant_id",
        tenantProviderType: typeof(Guid),
        versionGenerated: false,
        mutable: true,
        rootColumnCount: 4,
        discriminatorOrdinal: 4
    );

    private static readonly IReadOnlyList<ColumnDefinition> Definitions =
    [
        new("code", typeof(string), isNullable: false),
        new("tenant_id", typeof(Guid), isNullable: false),
        new("amount", typeof(decimal), isNullable: false),
        new("version", typeof(int), isNullable: false),
        new("voucher_kind", typeof(string), isNullable: false),
        new("recipient", typeof(string), isNullable: false),
        new("campaign", typeof(string), isNullable: false),
    ];

    public static EntityShape Shape => ShapeValue;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => Definitions;

    public static EntityAssociations Associations => EntityAssociations.None;

    public static int ConcreteTypeCount => 2;

    public static byte TypeTagOf(ScopedVoucher entity) =>
        entity switch
        {
            GiftVoucher => 0,
            PromoVoucher => 1,
            _ => throw new InvalidOperationException(
                $"Unmapped CLR subtype '{entity.GetType().FullName}'."
            ),
        };

    public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
        typeTag switch
        {
            0 => default(ColumnSet).With(AmountOrdinal).With(RecipientOrdinal),
            1 => default(ColumnSet).With(AmountOrdinal).With(CampaignOrdinal),
            _ => throw new ArgumentOutOfRangeException(nameof(typeTag), typeTag, "Unknown tag."),
        };

    public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

    public static void VerifyTypeTag<TColumns>(
        DbDataReader reader,
        TColumns columns,
        string id,
        byte expectedTag,
        Type expectedType
    )
        where TColumns : struct, IColumnMap
    {
        var discCol = columns[DiscriminatorOrdinal];

        if (reader.IsDBNull(discCol))
        {
            throw new WrongClassException(typeof(ScopedVoucher), expectedType, id, null);
        }

        var actual = reader.GetString(discCol);
        var expected = expectedTag == 0 ? "gift" : "promo";

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new WrongClassException(typeof(ScopedVoucher), expectedType, id, actual);
        }
    }

    public static void EnsureTenant(
        ScopedVoucher entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    )
    {
        if (entity.TenantId == Guid.Empty)
        {
            if ((assignment & TenantAssignment.AcceptUnset) != 0)
            {
                return;
            }

            throw new TenantMismatchException(typeof(ScopedVoucher), entity.Code, operation);
        }

        if (entity.TenantId != tenant)
        {
            throw new TenantMismatchException(typeof(ScopedVoucher), entity.Code, operation);
        }
    }

    public static void FillTenant(ScopedVoucher entity, Guid tenant)
    {
        if (entity.TenantId == Guid.Empty)
        {
            entity.TenantId = tenant;
        }
    }

    public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetString(columns[CodeOrdinal]);

    public static ScopedVoucher Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
        where TColumns : struct, IColumnMap
    {
        var tenant = reader.GetGuid(columns[TenantOrdinal]);
        var amount = reader.GetDecimal(columns[AmountOrdinal]);
        var version = reader.GetInt32(columns[VersionOrdinal]);
        var kind = reader.GetString(columns[DiscriminatorOrdinal]);

        return kind switch
        {
            "gift" => new GiftVoucher(
                id,
                tenant,
                amount,
                reader.GetString(columns[RecipientOrdinal]),
                version
            ),
            "promo" => new PromoVoucher(
                id,
                tenant,
                amount,
                reader.GetString(columns[CampaignOrdinal]),
                version
            ),
            _ => throw new WrongClassException(typeof(ScopedVoucher), null, id, kind),
        };
    }

    public static void Refresh<TColumns>(
        ScopedVoucher entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap
    {
        var kind = reader.GetString(columns[DiscriminatorOrdinal]);
        var expected = entity is GiftVoucher ? "gift" : "promo";

        if (!string.Equals(kind, expected, StringComparison.Ordinal))
        {
            throw new WrongClassException(
                typeof(ScopedVoucher),
                entity.GetType(),
                entity.Code,
                kind
            );
        }

        entity.Amount = reader.GetDecimal(columns[AmountOrdinal]);
        entity.Version = reader.GetInt32(columns[VersionOrdinal]);

        switch (entity)
        {
            case GiftVoucher gift:
                gift.Recipient = reader.GetString(columns[RecipientOrdinal]);

                break;
            case PromoVoucher promo:
                promo.Campaign = reader.GetString(columns[CampaignOrdinal]);

                break;
        }
    }

    public static void RefreshVersion<TColumns>(
        ScopedVoucher entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version = reader.GetInt32(columns[VersionOrdinal]);

    public static ScopedVoucherSnapshot Capture(ScopedVoucher entity) =>
        entity switch
        {
            GiftVoucher gift => new(0, gift.Amount, gift.Recipient, null),
            PromoVoucher promo => new(1, promo.Amount, null, promo.Campaign),
            _ => throw new InvalidOperationException("Unmapped subtype."),
        };

    public static string IdOf(ScopedVoucher entity) => entity.Code;

    public static ColumnSet Changes(ScopedVoucher entity, in ScopedVoucherSnapshot snapshot)
    {
        var changes = default(ColumnSet);

        if (entity.Amount != snapshot.Amount)
        {
            changes = changes.With(AmountOrdinal);
        }

        switch (entity)
        {
            case GiftVoucher gift
                when !string.Equals(gift.Recipient, snapshot.S0Recipient, StringComparison.Ordinal):
                changes = changes.With(RecipientOrdinal);

                break;
            case PromoVoucher promo
                when !string.Equals(promo.Campaign, snapshot.S1Campaign, StringComparison.Ordinal):
                changes = changes.With(CampaignOrdinal);

                break;
        }

        return changes;
    }

    public static void BindId(string id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(ScopedVoucher entity, ParameterSink sink) =>
        BindInsertFor(TypeTagOf(entity), entity, sink);

    public static void BindInsertFor(byte typeTag, ScopedVoucher entity, ParameterSink sink)
    {
        sink.Add(entity.Code);
        sink.Add(entity.TenantId);
        sink.Add(entity.Amount);
        sink.Add(entity.Version);
        sink.Add(typeTag == 0 ? "gift" : "promo");

        if (typeTag == 0)
        {
            sink.Add(((GiftVoucher)entity).Recipient);
        }
        else
        {
            sink.Add(((PromoVoucher)entity).Campaign);
        }
    }

    public static void BindUpdate(
        ScopedVoucher entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        foreach (var ordinal in changes)
        {
            switch (ordinal)
            {
                case AmountOrdinal:
                    sink.Add(entity.Amount);

                    break;
                case RecipientOrdinal:
                    sink.Add(((GiftVoucher)entity).Recipient);

                    break;
                case CampaignOrdinal:
                    sink.Add(((PromoVoucher)entity).Campaign);

                    break;
            }
        }

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version + 1);
        }

        sink.Add(entity.Code);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version);
        }
    }

    public static void BindVersion(ScopedVoucher entity, ParameterSink sink) =>
        sink.Add(entity.Version);

    public static bool MatchesRowVersion<TColumns>(
        ScopedVoucher entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        reader.GetInt32(columns[VersionOrdinal]) == entity.Version;

    public static void AdvanceVersion(ScopedVoucher entity) => entity.Version++;

    public static void AcceptGeneratedVersion(ScopedVoucher entity, uint version) { }

    public static void AcceptInsertedVersion(ScopedVoucher entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        ScopedVoucher entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(ScopedVoucher entity, CollectionCascade cascade) { }

    public static void Verify() { }
}
