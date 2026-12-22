using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Enums;
using Torpor.Sql.Schema;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance;

/// <summary>
/// Live PostgreSQL 18 scenarios for ADR-0034 Slices 2 &amp; 3 runtime using hand-wired
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}"/> fixtures (Native AOT clean).
/// A suite inherits these tests with <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract class TphRuntimeScenarios(ScenarioDatabase database)
{
    private const string SchemaName = "tph_rt";

    private const string SchemaDdl = """
        CREATE SCHEMA IF NOT EXISTS tph_rt;

        CREATE TABLE IF NOT EXISTS tph_rt.payments (
            id uuid PRIMARY KEY,
            amount numeric(18, 2) NOT NULL,
            version integer NOT NULL,
            payment_kind text NOT NULL,
            last_four text NULL,
            installments integer NULL,
            iban text NULL
        );
        """;

    private const string ValidEnumSchema = "tph_sv_valid";
    private const string InvalidEnumSchema = "tph_sv_invalid";

    private static readonly ConditionalWeakTable<ScenarioDatabase, SchemaGate> SchemaGates = new();
    private static readonly ConditionalWeakTable<ScenarioDatabase, SemaphoreSlim> EnumSchemaGates =
        new();

    [Test]
    public async Task ValidateSchemaAcceptsNullableSubtypeColumnsAndDetectsNotNullAndEnumMismatches()
    {
        var gate = EnumSchemaGates.GetValue(database, static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync();

        try
        {
            await ExecuteAsync(
                $"""
                DROP SCHEMA IF EXISTS {ValidEnumSchema} CASCADE;
                DROP SCHEMA IF EXISTS {InvalidEnumSchema} CASCADE;

                CREATE SCHEMA {ValidEnumSchema};
                CREATE TYPE {ValidEnumSchema}.payment_kind AS ENUM ('card', 'credit_card', 'wire');
                CREATE TABLE {ValidEnumSchema}.enum_payments (
                    id uuid PRIMARY KEY,
                    amount numeric(18, 2) NOT NULL,
                    version integer NOT NULL,
                    payment_kind {ValidEnumSchema}.payment_kind NOT NULL,
                    last_four text NULL,
                    installments integer NULL,
                    iban text NULL
                );

                CREATE SCHEMA {InvalidEnumSchema};
                CREATE TYPE {InvalidEnumSchema}.payment_kind AS ENUM ('card', 'credit_card', 'wire');
                CREATE TABLE {InvalidEnumSchema}.enum_payments (
                    id uuid PRIMARY KEY,
                    amount numeric(18, 2) NOT NULL,
                    version integer NOT NULL,
                    payment_kind {InvalidEnumSchema}.payment_kind NULL,
                    last_four text NOT NULL,
                    installments integer NULL,
                    iban text NULL
                );
                """
            );

            var validFactory = SessionFactory.Create(
                NpgsqlProvider.Create(database.DataSource),
                static catalog =>
                {
                    catalog.Add<
                        ValidEnumPaymentPersistence,
                        ValidEnumPayment,
                        Guid,
                        PaymentSnapshot
                    >();
                    catalog.AddEnumColumn(
                        NativeEnumColumn.Of(
                            ValidEnumSchema,
                            "enum_payments",
                            "payment_kind",
                            $"{ValidEnumSchema}.payment_kind",
                            ["card", "credit_card", "wire"]
                        )
                    );
                }
            );

            await validFactory.ValidateSchemaAsync();

            var mismatchedFactory = SessionFactory.Create(
                NpgsqlProvider.Create(database.DataSource),
                static catalog =>
                {
                    catalog.Add<
                        InvalidEnumPaymentPersistence,
                        InvalidEnumPayment,
                        Guid,
                        PaymentSnapshot
                    >();
                    catalog.AddEnumColumn(
                        NativeEnumColumn.Of(
                            InvalidEnumSchema,
                            "enum_payments",
                            "payment_kind",
                            $"{InvalidEnumSchema}.payment_kind",
                            ["card", "credit_card", "ach"]
                        )
                    );
                }
            );

            var failure = await Assert
                .That(() => mismatchedFactory.ValidateSchemaAsync())
                .Throws<SchemaValidationException>();

            var mismatches = failure!.Mismatches;

            await Assert
                .That(
                    mismatches.Any(m =>
                        m.Column == "last_four" && m.Kind == SchemaMismatchKind.ColumnRejectsNull
                    )
                )
                .IsTrue();

            await Assert
                .That(
                    mismatches.Any(m =>
                        m.Column == "payment_kind" && m.Kind == SchemaMismatchKind.ColumnAllowsNull
                    )
                )
                .IsTrue();

            await Assert
                .That(
                    mismatches.Any(m =>
                        m.Column == "payment_kind" && m.Kind == SchemaMismatchKind.EnumTypeLabels
                    )
                )
                .IsTrue();
        }
        finally
        {
            await ExecuteAsync(
                $"""
                DROP SCHEMA IF EXISTS {ValidEnumSchema} CASCADE;
                DROP SCHEMA IF EXISTS {InvalidEnumSchema} CASCADE;
                """
            );

            gate.Release();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task IdentitySharingAndColdWarmWrongClassParity(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreatePaymentFactory(database.DataSource);
        var cardId = Guid.NewGuid();
        var creditId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add<CardPayment>(new CardPayment(cardId, 25.00m, "4242"));
            seed.Add<CreditCardPayment>(new CreditCardPayment(creditId, 120.00m, "1234", 3));
            await seed.Flush(api);
        }

        await using (var rootFirst = factory.OpenSession())
        {
            var asRoot = await rootFirst.Get<Payment, Guid>(api, cardId);
            var asCard = await rootFirst.Get<CardPayment, Guid>(api, cardId);

            await Assert.That(asRoot).IsNotNull();
            await Assert.That(ReferenceEquals(asRoot, asCard)).IsTrue();
        }

        await using (var leafFirst = factory.OpenSession())
        {
            var asCredit = await leafFirst.Get<CreditCardPayment, Guid>(api, creditId);
            var asCard = await leafFirst.Get<CardPayment, Guid>(api, creditId);
            var asRoot = await leafFirst.Get<Payment, Guid>(api, creditId);

            await Assert.That(asCredit).IsNotNull();
            await Assert.That(ReferenceEquals(asCredit, asCard)).IsTrue();
            await Assert.That(ReferenceEquals(asCredit, asRoot)).IsTrue();
        }

        await using (var cold = factory.OpenSession())
        {
            var ex = await Assert
                .That(async () => await cold.Get<WirePayment, Guid>(api, cardId))
                .Throws<WrongClassException>();

            await Assert.That(ex!.RootType).IsEqualTo(typeof(Payment));
            await Assert.That(ex.ExpectedType).IsEqualTo(typeof(WirePayment));
            await Assert.That(ex.Identifier).IsEqualTo(cardId);
        }

        await using (var warm = factory.OpenSession())
        {
            warm.DefaultReadOnly = true;

            var card = await warm.Get<CardPayment, Guid>(api, cardId);

            await Assert.That(card).IsNotNull();
            await Assert.That(warm.IsReadOnly(card!)).IsTrue();

            warm.DefaultReadOnly = false;

            await Assert
                .That(async () => await warm.Get<WirePayment, Guid>(api, cardId))
                .Throws<WrongClassException>();

            await Assert.That(warm.IsReadOnly(card!)).IsTrue();

            warm.Delete(card!);

            var removed = await warm.Get<WirePayment, Guid>(api, cardId);

            await Assert.That(removed).IsNull();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshAfterExternalDiscriminatorChangeThrowsWrongClass(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreatePaymentFactory(database.DataSource);
        var id = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add<CardPayment>(new CardPayment(id, 40.00m, "5555"));
            await seed.Flush(api);
        }

        await using (var session = factory.OpenSession())
        {
            var card = await session.Get<CardPayment, Guid>(api, id);

            await Assert.That(card).IsNotNull();

            await ExecuteAsync(
                $"UPDATE tph_rt.payments SET payment_kind = 'wire', last_four = NULL, iban = 'DE890001' WHERE id = '{id}'"
            );

            await Assert
                .That(async () =>
                {
                    var query = session
                        .CreateSQLQuery(
                            $"SELECT id, amount, version, payment_kind, last_four, installments, iban FROM tph_rt.payments WHERE id = {id}"
                        )
                        .AddEntity<Payment>(EntityRefresh.Full);

                    if (api == SessionApi.Sync)
                    {
                        _ = query.List();
                    }
                    else
                    {
                        _ = await query.ListAsync();
                    }
                })
                .Throws<WrongClassException>();

            await Assert.That(card!.Amount).IsEqualTo(40.00m);
            await Assert.That(card.LastFour).IsEqualTo("5555");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task PolymorphicAddFlushUpdateAndDeleteRoundTrips(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreatePaymentFactory(database.DataSource);
        var cardId = Guid.NewGuid();
        var creditId = Guid.NewGuid();
        var wireId = Guid.NewGuid();

        await using (var write = factory.OpenSession())
        {
            write.Add<CardPayment>(new CardPayment(cardId, 10.50m, "1111"));
            write.Add<CreditCardPayment>(new CreditCardPayment(creditId, 250.75m, "2222", 12));
            write.Add<WirePayment>(new WirePayment(wireId, 500.00m, "DE89370400440532013000"));
            await write.Flush(api);

            var unmapped = new CryptoPayment(Guid.NewGuid(), 1.00m, "0xdeadbeef");

            await Assert
                .That(() => write.Add<Payment>(unmapped))
                .Throws<InvalidOperationException>();

            await Assert
                .That(() => write.Delete<CardPayment>(unmapped))
                .Throws<InvalidOperationException>();
        }

        await using (var update = factory.OpenSession())
        {
            var card = (CardPayment)(await update.Get<Payment, Guid>(api, cardId))!;
            var credit = (CreditCardPayment)(await update.Get<Payment, Guid>(api, creditId))!;
            var wire = (WirePayment)(await update.Get<Payment, Guid>(api, wireId))!;

            card.LastFour = "9999";
            credit.Installments = 6;
            wire.Iban = "GB29NWBK60161331926819";
            await update.Flush(api);
        }

        await using (
            var checkCmd = database.DataSource.CreateCommand(
                $"SELECT payment_kind, last_four, installments, iban FROM tph_rt.payments WHERE id = '{cardId}'"
            )
        )
        {
            await using var reader = await checkCmd.ExecuteReaderAsync();

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetString(0)).IsEqualTo("card");
            await Assert.That(reader.GetString(1)).IsEqualTo("9999");
            await Assert.That(reader.IsDBNull(2)).IsTrue();
            await Assert.That(reader.IsDBNull(3)).IsTrue();
        }

        await using (var verify = factory.OpenSession())
        {
            var card = (CardPayment)(await verify.Get<Payment, Guid>(api, cardId))!;
            var credit = (CreditCardPayment)(await verify.Get<Payment, Guid>(api, creditId))!;
            var wire = (WirePayment)(await verify.Get<Payment, Guid>(api, wireId))!;

            await Assert.That(card.LastFour).IsEqualTo("9999");
            await Assert.That(card.Version).IsEqualTo(2);
            await Assert.That(credit.Installments).IsEqualTo(6);
            await Assert.That(credit.Version).IsEqualTo(2);
            await Assert.That(wire.Iban).IsEqualTo("GB29NWBK60161331926819");
            await Assert.That(wire.Version).IsEqualTo(2);

            verify.Delete(card);
            await verify.Flush(api);
        }

        await using (var afterDelete = factory.OpenSession())
        {
            await Assert.That(await afterDelete.Get<Payment, Guid>(api, cardId)).IsNull();
            await Assert.That(await afterDelete.Get<Payment, Guid>(api, creditId)).IsNotNull();
            await Assert.That(await afterDelete.Get<Payment, Guid>(api, wireId)).IsNotNull();
        }
    }

    private async Task EnsureSchemaAsync()
    {
        var gate = SchemaGates.GetOrCreateValue(database);

        if (gate.Ready)
        {
            return;
        }

        await gate.Lock.WaitAsync();

        try
        {
            if (gate.Ready)
            {
                return;
            }

            await ExecuteAsync(SchemaDdl);
            gate.Ready = true;
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    private static SessionFactory CreatePaymentFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();

            catalog.AddSubclass<Payment, CardPayment>(
                DiscriminatorFilter.Of("card", "credit_card")
            );

            catalog.AddSubclass<Payment, CreditCardPayment>(DiscriminatorFilter.Of("credit_card"));
            catalog.AddSubclass<Payment, WirePayment>(DiscriminatorFilter.Of("wire"));
        });

    private sealed class SchemaGate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public volatile bool Ready;
    }

    private abstract class Payment(Guid id, decimal amount, int version = 1)
    {
        public Guid Id { get; set; } = id;

        public decimal Amount { get; set; } = amount;

        public int Version { get; set; } = version;
    }

    private class CardPayment(Guid id, decimal amount, string lastFour, int version = 1)
        : Payment(id, amount, version)
    {
        public string LastFour { get; set; } = lastFour;
    }

    private sealed class CreditCardPayment(
        Guid id,
        decimal amount,
        string lastFour,
        int installments,
        int version = 1
    ) : CardPayment(id, amount, lastFour, version)
    {
        public int Installments { get; set; } = installments;
    }

    private sealed class WirePayment(Guid id, decimal amount, string iban, int version = 1)
        : Payment(id, amount, version)
    {
        public string Iban { get; set; } = iban;
    }

    private sealed class CryptoPayment(Guid id, decimal amount, string wallet, int version = 1)
        : CardPayment(id, amount, "0000", version)
    {
        public string Wallet { get; } = wallet;
    }

    private sealed class ValidEnumPayment(Guid id)
    {
        public Guid Id { get; } = id;
    }

    private sealed class InvalidEnumPayment(Guid id)
    {
        public Guid Id { get; } = id;
    }

    private readonly record struct PaymentSnapshot(
        byte TypeTag,
        decimal Amount,
        string? S0LastFour,
        string? S1LastFour,
        int S1Installments,
        string? S2Iban
    );

    private sealed class PaymentPersistence : IEntityPersistence<Payment, Guid, PaymentSnapshot>
    {
        public const int IdOrdinal = 0;
        public const int AmountOrdinal = 1;
        public const int VersionOrdinal = 2;
        public const int DiscriminatorOrdinal = 3;
        public const int LastFourOrdinal = 4;
        public const int InstallmentsOrdinal = 5;
        public const int IbanOrdinal = 6;

        private const byte CardTag = 0;
        private const byte CreditCardTag = 1;
        private const byte WireTag = 2;

        private static readonly EntityShape ShapeValue = EntityShape.Create(
            TableName.From(SchemaName, "payments"),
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

        public static EntityShape Shape => ShapeValue;

        public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => Definitions;

        public static EntityAssociations Associations => EntityAssociations.None;

        public static int ConcreteTypeCount => 3;

        public static byte TypeTagOf(Payment entity) =>
            entity switch
            {
                CreditCardPayment => CreditCardTag,
                WirePayment => WireTag,
                CardPayment exact when exact.GetType() == typeof(CardPayment) => CardTag,
                _ => throw new InvalidOperationException(
                    $"Unmapped CLR subtype '{entity.GetType().FullName}'."
                ),
            };

        public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
            typeTag switch
            {
                CardTag => default(ColumnSet).With(AmountOrdinal).With(LastFourOrdinal),
                CreditCardTag => default(ColumnSet)
                    .With(AmountOrdinal)
                    .With(LastFourOrdinal)
                    .With(InstallmentsOrdinal),
                WireTag => default(ColumnSet).With(AmountOrdinal).With(IbanOrdinal),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(typeTag),
                    typeTag,
                    "Unknown tag."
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

            if (!string.Equals(actual, DiscriminatorOf(expectedTag), StringComparison.Ordinal))
            {
                throw new WrongClassException(typeof(Payment), expectedType, id, actual);
            }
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
                throw new WrongClassException(typeof(Payment), null, id, null);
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
                "wire" => new WirePayment(
                    id,
                    amount,
                    reader.GetString(columns[IbanOrdinal]),
                    version
                ),
                _ => throw new WrongClassException(typeof(Payment), null, id, kind),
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
            var expected = DiscriminatorOf(tag);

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

        public static PaymentSnapshot Capture(Payment entity) =>
            entity switch
            {
                CreditCardPayment cc => new(
                    CreditCardTag,
                    cc.Amount,
                    null,
                    cc.LastFour,
                    cc.Installments,
                    null
                ),
                WirePayment wire => new(WireTag, wire.Amount, null, null, 0, wire.Iban),
                CardPayment card => new(CardTag, card.Amount, card.LastFour, null, 0, null),
                _ => throw new InvalidOperationException("Unmapped subtype."),
            };

        public static Guid IdOf(Payment entity) => entity.Id;

        public static ColumnSet Changes(Payment entity, in PaymentSnapshot snapshot)
        {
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
                    if (
                        !string.Equals(card.LastFour, snapshot.S0LastFour, StringComparison.Ordinal)
                    )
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
            sink.Add(entity.Id);
            sink.Add(entity.Amount);
            sink.Add(entity.Version);
            sink.Add(DiscriminatorOf(typeTag));

            switch (typeTag)
            {
                case CardTag:
                    sink.Add(((CardPayment)entity).LastFour);

                    break;
                case CreditCardTag:
                    var cc = (CreditCardPayment)entity;

                    sink.Add(cc.LastFour);
                    sink.Add(cc.Installments);

                    break;
                case WireTag:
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
            foreach (var ordinal in changes)
            {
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
                        throw new ArgumentOutOfRangeException(
                            nameof(changes),
                            ordinal,
                            "Unexpected ordinal."
                        );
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

        public static void BindVersion(Payment entity, ParameterSink sink) =>
            sink.Add(entity.Version);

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

        private static string DiscriminatorOf(byte tag) =>
            tag switch
            {
                CardTag => "card",
                CreditCardTag => "credit_card",
                WireTag => "wire",
                _ => throw new ArgumentOutOfRangeException(nameof(tag), tag, "Unknown tag."),
            };
    }

    private sealed class ValidEnumPaymentPersistence
        : IEntityPersistence<ValidEnumPayment, Guid, PaymentSnapshot>
    {
        private static readonly EntityShape ShapeValue = EntityShape.Create(
            TableName.From(ValidEnumSchema, "enum_payments"),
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
            new(
                "payment_kind",
                typeof(string),
                isNullable: false,
                $"{ValidEnumSchema}.payment_kind"
            ),
            new("last_four", typeof(string), isNullable: false),
            new("installments", typeof(int), isNullable: false),
            new("iban", typeof(string), isNullable: false),
        ];

        public static EntityShape Shape => ShapeValue;

        public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => Definitions;

        public static EntityAssociations Associations => EntityAssociations.None;

        public static int ConcreteTypeCount => 1;

        public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
            default(ColumnSet).With(1).With(4).With(5).With(6);

        public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

        public static void EnsureTenant(
            ValidEnumPayment entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(ValidEnumPayment entity, Guid tenant) { }

        public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

        public static ValidEnumPayment Hydrate<TColumns>(
            DbDataReader reader,
            TColumns columns,
            Guid id
        )
            where TColumns : struct, IColumnMap => new(id);

        public static void Refresh<TColumns>(
            ValidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            ValidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static PaymentSnapshot Capture(ValidEnumPayment entity) => default;

        public static Guid IdOf(ValidEnumPayment entity) => entity.Id;

        public static ColumnSet Changes(ValidEnumPayment entity, in PaymentSnapshot snapshot) =>
            default;

        public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(ValidEnumPayment entity, ParameterSink sink) =>
            sink.Add(entity.Id);

        public static void BindInsertFor(
            byte typeTag,
            ValidEnumPayment entity,
            ParameterSink sink
        ) => sink.Add(entity.Id);

        public static void BindUpdate(
            ValidEnumPayment entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(ValidEnumPayment entity, ParameterSink sink) { }

        public static bool MatchesRowVersion<TColumns>(
            ValidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(ValidEnumPayment entity) { }

        public static void AcceptGeneratedVersion(ValidEnumPayment entity, uint version) { }

        public static void AcceptInsertedVersion(ValidEnumPayment entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            ValidEnumPayment entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(
            ValidEnumPayment entity,
            CollectionCascade cascade
        ) { }

        public static void Verify() { }
    }

    private sealed class InvalidEnumPaymentPersistence
        : IEntityPersistence<InvalidEnumPayment, Guid, PaymentSnapshot>
    {
        private static readonly EntityShape ShapeValue = EntityShape.Create(
            TableName.From(InvalidEnumSchema, "enum_payments"),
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
            new(
                "payment_kind",
                typeof(string),
                isNullable: false,
                $"{InvalidEnumSchema}.payment_kind"
            ),
            new("last_four", typeof(string), isNullable: false),
            new("installments", typeof(int), isNullable: false),
            new("iban", typeof(string), isNullable: false),
        ];

        public static EntityShape Shape => ShapeValue;

        public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => Definitions;

        public static EntityAssociations Associations => EntityAssociations.None;

        public static int ConcreteTypeCount => 1;

        public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
            default(ColumnSet).With(1).With(4).With(5).With(6);

        public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

        public static void EnsureTenant(
            InvalidEnumPayment entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(InvalidEnumPayment entity, Guid tenant) { }

        public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

        public static InvalidEnumPayment Hydrate<TColumns>(
            DbDataReader reader,
            TColumns columns,
            Guid id
        )
            where TColumns : struct, IColumnMap => new(id);

        public static void Refresh<TColumns>(
            InvalidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            InvalidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static PaymentSnapshot Capture(InvalidEnumPayment entity) => default;

        public static Guid IdOf(InvalidEnumPayment entity) => entity.Id;

        public static ColumnSet Changes(InvalidEnumPayment entity, in PaymentSnapshot snapshot) =>
            default;

        public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(InvalidEnumPayment entity, ParameterSink sink) =>
            sink.Add(entity.Id);

        public static void BindInsertFor(
            byte typeTag,
            InvalidEnumPayment entity,
            ParameterSink sink
        ) => sink.Add(entity.Id);

        public static void BindUpdate(
            InvalidEnumPayment entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(InvalidEnumPayment entity, ParameterSink sink) { }

        public static bool MatchesRowVersion<TColumns>(
            InvalidEnumPayment entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(InvalidEnumPayment entity) { }

        public static void AcceptGeneratedVersion(InvalidEnumPayment entity, uint version) { }

        public static void AcceptInsertedVersion(InvalidEnumPayment entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            InvalidEnumPayment entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(
            InvalidEnumPayment entity,
            CollectionCascade cascade
        ) { }

        public static void Verify() { }
    }
}
