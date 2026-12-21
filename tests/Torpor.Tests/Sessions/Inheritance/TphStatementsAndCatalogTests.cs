using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class TphStatementsAndCatalogTests
{
    private static readonly DatabaseProvider Provider = new(
        PostgreSqlDialect.Instance,
        new NoopBinder(),
        new ScriptedDataSource(new ScriptedDriver())
    );

    [Test]
    public async Task EntityStatementSyntaxRejectsDiscriminatorOrdinalInUpdateAndColumnArrayUpdate()
    {
        var syntax = new EntityStatementSyntax(PaymentPersistence.Shape);
        var withDiscriminator = default(ColumnSet).With(PaymentPersistence.DiscriminatorOrdinal);

        await Assert
            .That(() => syntax.Update(withDiscriminator))
            .Throws<ArgumentException>()
            .WithMessageContaining("discriminator");

        await Assert
            .That(() =>
                syntax.ColumnArrayUpdate(withDiscriminator, PaymentPersistence.ColumnDefinitions)
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("discriminator");
    }

    [Test]
    public async Task ColumnArrayUpdateStatementOfRejectsEmptyAssignmentsWhenUnversioned()
    {
        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [],
                    [ColumnArrayUpdateColumn.Of(ColumnReference.Named("id"), null)]
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task EntityStatementsExcludesDiscriminatorAndBuildsPerTypeTagSql()
    {
        var statements = new EntityStatements(
            PaymentPersistence.Shape,
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions: PaymentPersistence.ColumnDefinitions,
            concreteTypeCount: PaymentPersistence.ConcreteTypeCount,
            updatableColumnsFor: PaymentPersistence.UpdatableColumnsFor
        );

        var updatable = new List<int>();

        foreach (var ordinal in statements.UpdatableColumns)
        {
            updatable.Add(ordinal);
        }

        await Assert.That(updatable).DoesNotContain(PaymentPersistence.DiscriminatorOrdinal);

        await Assert
            .That(statements.InsertFor(PaymentDiscriminator.CardTag))
            .IsEqualTo(
                "INSERT INTO \"billing\".\"payments\" (\"id\", \"amount\", \"version\", \"payment_kind\", \"last_four\") VALUES ($1, $2, $3, $4, $5)"
            );

        await Assert
            .That(statements.InsertFor(PaymentDiscriminator.CreditCardTag))
            .IsEqualTo(
                "INSERT INTO \"billing\".\"payments\" (\"id\", \"amount\", \"version\", \"payment_kind\", \"last_four\", \"installments\") VALUES ($1, $2, $3, $4, $5, $6)"
            );

        await Assert
            .That(statements.InsertFor(PaymentDiscriminator.WireTag))
            .IsEqualTo(
                "INSERT INTO \"billing\".\"payments\" (\"id\", \"amount\", \"version\", \"payment_kind\", \"iban\") VALUES ($1, $2, $3, $4, $5)"
            );

        await Assert
            .That(statements.FullUpdateFor(PaymentDiscriminator.CardTag))
            .IsEqualTo(
                "UPDATE \"billing\".\"payments\" SET \"amount\" = $1, \"last_four\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5"
            );

        await Assert
            .That(statements.FullUpdateFor(PaymentDiscriminator.WireTag))
            .IsEqualTo(
                "UPDATE \"billing\".\"payments\" SET \"amount\" = $1, \"iban\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5"
            );

        await Assert
            .That(statements.ColumnArrayFullUpdateFor(PaymentDiscriminator.CardTag))
            .IsEqualTo(
                "UPDATE \"billing\".\"payments\" AS \"t\" SET \"amount\" = \"v\".\"c0\", \"last_four\" = \"v\".\"c1\", \"version\" = \"v\".\"c2\" "
                    + "FROM unnest($1, $2, $3, $4, $5) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"c2\", \"c3\", \"c4\", \"ord\") "
                    + "WHERE \"t\".\"id\" = \"v\".\"c3\" AND \"t\".\"version\" = \"v\".\"c4\" RETURNING \"v\".\"ord\""
            );

        await Assert
            .That(statements.ColumnArrayFullUpdateFor(PaymentDiscriminator.WireTag))
            .IsEqualTo(
                "UPDATE \"billing\".\"payments\" AS \"t\" SET \"amount\" = \"v\".\"c0\", \"iban\" = \"v\".\"c1\", \"version\" = \"v\".\"c2\" "
                    + "FROM unnest($1, $2, $3, $4, $5) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"c2\", \"c3\", \"c4\", \"ord\") "
                    + "WHERE \"t\".\"id\" = \"v\".\"c3\" AND \"t\".\"version\" = \"v\".\"c4\" RETURNING \"v\".\"ord\""
            );

        await Assert.That(() => statements.InsertFor(3)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task DisablingColumnArrayUpdateIsScopedByDataSourceAndTypeTag()
    {
        var statements = new EntityStatements(
            PaymentPersistence.Shape,
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions: PaymentPersistence.ColumnDefinitions,
            concreteTypeCount: PaymentPersistence.ConcreteTypeCount,
            updatableColumnsFor: PaymentPersistence.UpdatableColumnsFor
        );

        var sourceA = new ScriptedDataSource(new ScriptedDriver());
        var sourceB = new ScriptedDataSource(new ScriptedDriver());

        statements.DisableColumnArrayUpdateFor(sourceA, PaymentDiscriminator.WireTag);

        await Assert
            .That(statements.IsColumnArrayUpdateDisabledFor(sourceA, PaymentDiscriminator.WireTag))
            .IsTrue();

        await Assert
            .That(statements.IsColumnArrayUpdateDisabledFor(sourceA, PaymentDiscriminator.CardTag))
            .IsFalse();

        await Assert
            .That(statements.IsColumnArrayUpdateDisabledFor(sourceB, PaymentDiscriminator.WireTag))
            .IsFalse();
    }

    [Test]
    public async Task SubclassModelReusesExactRootEntityShape()
    {
        var catalog = NewPaymentCatalog();
        var compiled = CompiledCatalog.Compile(catalog, Provider);

        await Assert
            .That(ReferenceEquals(compiled.ShapeOf<CardPayment>(), compiled.ShapeOf<Payment>()))
            .IsTrue();

        await Assert
            .That(
                ReferenceEquals(compiled.ShapeOf<CreditCardPayment>(), compiled.ShapeOf<Payment>())
            )
            .IsTrue();

        await Assert
            .That(ReferenceEquals(compiled.ShapeOf<WirePayment>(), compiled.ShapeOf<Payment>()))
            .IsTrue();
    }

    [Test]
    public async Task CompileRefusesUnregisteredNonTphDuplicateChainedAndSelfSubclasses()
    {
        var unregistered = new MappingCatalog();

        unregistered.AddSubclass<Payment, CardPayment>();

        await Assert
            .That(() => CompiledCatalog.Compile(unregistered, Provider))
            .Throws<InvalidOperationException>();

        var nonTph = new MappingCatalog();

        nonTph.Add<FlatRootPersistence, FlatRoot, Guid, FlatRootSnapshot>();
        nonTph.AddSubclass<FlatRoot, FlatSub>();

        await Assert
            .That(() => CompiledCatalog.Compile(nonTph, Provider))
            .Throws<InvalidOperationException>();

        var chained = NewPaymentCatalog();

        await Assert
            .That(() => chained.AddSubclass<CardPayment, CreditCardPayment>())
            .Throws<InvalidOperationException>();

        var chainedUnregistered = new MappingCatalog();

        chainedUnregistered.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
        chainedUnregistered.AddSubclass<Payment, CardPayment>();
        chainedUnregistered.AddSubclass<CardPayment, CreditCardPayment>();

        await Assert
            .That(() => CompiledCatalog.Compile(chainedUnregistered, Provider))
            .Throws<InvalidOperationException>();

        var self = new MappingCatalog();

        self.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();

        await Assert
            .That(() => self.AddSubclass<Payment, Payment>())
            .Throws<InvalidOperationException>();

        var duplicate = NewPaymentCatalog();

        await Assert
            .That(() => duplicate.AddSubclass<Payment, CardPayment>())
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task CompareSchemaEnforcesAdr0029TphNullabilityAndEmitsOneTable()
    {
        var catalog = NewPaymentCatalog();
        var compiled = CompiledCatalog.Compile(catalog, Provider);
        var table = TableName.From("billing", "payments");
        var text = DatabaseTypeName.From("pg_catalog", "text");
        var uuid = DatabaseTypeName.From("pg_catalog", "uuid");
        var numeric = DatabaseTypeName.From("pg_catalog", "numeric");
        var int4 = DatabaseTypeName.From("pg_catalog", "int4");

        // Nullable subtype columns pass even though C# ColumnDefinitions mark them non-nullable.
        var matching = new DatabaseSchema(
            ["billing"],
            [
                new(table, "id", uuid, null, "uuid", IsNullable: false, true, true),
                new(table, "amount", numeric, null, "numeric", IsNullable: false, true, true),
                new(table, "version", int4, null, "int4", IsNullable: false, true, true),
                new(table, "payment_kind", text, null, "text", IsNullable: false, true, true),
                new(table, "last_four", text, null, "text", IsNullable: true, false, true),
                new(table, "installments", int4, null, "int4", IsNullable: true, false, true),
                new(table, "iban", text, null, "text", IsNullable: true, false, true),
            ],
            [],
            []
        );

        await Assert
            .That(compiled.CompareSchema(matching, AcceptAllSchemaReader.Instance))
            .IsEmpty();

        // NOT NULL subtype column triggers ColumnRejectsNull; nullable discriminator triggers ColumnAllowsNull.
        var broken = new DatabaseSchema(
            ["billing"],
            [
                new(table, "id", uuid, null, "uuid", IsNullable: false, true, true),
                new(table, "amount", numeric, null, "numeric", IsNullable: false, true, true),
                new(table, "version", int4, null, "int4", IsNullable: false, true, true),
                new(table, "payment_kind", text, null, "text", IsNullable: true, false, true),
                new(table, "last_four", text, null, "text", IsNullable: false, true, true),
                new(table, "installments", int4, null, "int4", IsNullable: true, false, true),
                new(table, "iban", text, null, "text", IsNullable: true, false, true),
            ],
            [],
            []
        );

        var mismatches = compiled.CompareSchema(broken, AcceptAllSchemaReader.Instance);

        await Assert.That(mismatches.Count).IsEqualTo(2);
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
                    m.Column == "last_four" && m.Kind == SchemaMismatchKind.ColumnRejectsNull
                )
            )
            .IsTrue();
    }

    private static MappingCatalog NewPaymentCatalog()
    {
        var catalog = new MappingCatalog();

        catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
        catalog.AddSubclass<Payment, CardPayment>();
        catalog.AddSubclass<Payment, CreditCardPayment>();
        catalog.AddSubclass<Payment, WirePayment>();

        return catalog;
    }

    private sealed class AcceptAllSchemaReader : ISchemaReader
    {
        public static readonly AcceptAllSchemaReader Instance = new();

        public Task<DatabaseSchema> ReadAsync(
            DbConnection connection,
            IReadOnlyCollection<string> schemas,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public bool Stores(ColumnDefinition column, DatabaseColumn actual) => true;

        public string Describe(ColumnDefinition column) => "any";
    }

    private class FlatRoot(Guid id)
    {
        public Guid Id { get; set; } = id;
    }

    private sealed class FlatSub(Guid id) : FlatRoot(id);

    private readonly record struct FlatRootSnapshot;

    private sealed class FlatRootPersistence : IEntityPersistence<FlatRoot, Guid, FlatRootSnapshot>
    {
        private static readonly EntityShape ShapeValue = EntityShape.Create(
            TableName.From("flat_roots"),
            ["id"],
            ["id"]
        );

        public static EntityShape Shape => ShapeValue;

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void EnsureTenant(
            FlatRoot entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(FlatRoot entity, Guid tenant) { }

        public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

        public static FlatRoot Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
            where TColumns : struct, IColumnMap => new(id);

        public static void Refresh<TColumns>(FlatRoot entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            FlatRoot entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => throw new InvalidOperationException();

        public static FlatRootSnapshot Capture(FlatRoot entity) => default;

        public static Guid IdOf(FlatRoot entity) => entity.Id;

        public static ColumnSet Changes(FlatRoot entity, in FlatRootSnapshot snapshot) => default;

        public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(FlatRoot entity, ParameterSink sink) => sink.Add(entity.Id);

        public static void BindUpdate(
            FlatRoot entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) => throw new ArgumentException("FlatRoot has no updatable columns.", nameof(changes));

        public static void BindVersion(FlatRoot entity, ParameterSink sink) { }

        public static bool MatchesRowVersion<TColumns>(
            FlatRoot entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(FlatRoot entity) { }

        public static void AcceptGeneratedVersion(FlatRoot entity, uint version) { }

        public static void AcceptInsertedVersion(FlatRoot entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            FlatRoot entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(FlatRoot entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }
}
