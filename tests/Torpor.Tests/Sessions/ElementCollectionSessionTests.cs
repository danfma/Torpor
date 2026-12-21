using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed class ElementCollectionSessionTests
{
    [Test]
    public async Task RejectWritesPreservesDirtyStateAndRetrySucceeds()
    {
        var driver = new ScriptedDriver
        {
            SupportsBatches = true,
            FailsExecuteAfter = 0,
            AffectedFor = static _ => 1,
        };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(1, "t1") { Tags = new[] { "alpha", "beta" } };

        session.Add(owner);

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        await Assert.That(session.IsDirty()).IsTrue();

        driver.FailsExecuteAfter = -1;
        driver.BatchSizes.Clear();
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(driver.BatchSizes).IsEquivalentTo([3], CollectionOrdering.Matching);
        await Assert.That(driver.Events).Contains("begin");
        await Assert.That(driver.Events).Contains("execute-in-transaction");
    }

    [Test]
    public async Task ForgottenNewOwnerEmitsZeroStatements()
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(1, "t1") { Tags = ["a", "b"] };

        session.Add(owner);
        session.Delete(owner);
        session.Flush();

        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task UnseenDeleteEmitsUnconditionalElementDeleteAndOwnerDeleteWithoutLoading()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(42, "ghost");

        session.Delete(owner);
        session.Flush();

        await Assert.That(driver.ReaderCalls).IsEqualTo(0);
        // 4 element collections (Tags, Notes, Scores, Flags) + 1 owner DELETE = 5 commands in one batch.
        await Assert.That(driver.BatchSizes).IsEquivalentTo([5], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ElementInsertRespectsOptimisticLockTrueAndFalse()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(7, "t7", version: 3);

        session.Add(owner);
        session.Flush();

        // Opt-out bag (Notes) does not bump owner version or run guard step (1 single statement).
        driver.BatchSizes.Clear();
        var beforeQuiet = driver.NonQueryCalls;

        owner.Notes.Add("quiet");
        session.Flush();

        await Assert.That(owner.Version).IsEqualTo(3);
        await Assert.That(driver.BatchSizes.Count).IsEqualTo(0);
        await Assert.That(driver.NonQueryCalls - beforeQuiet).IsEqualTo(1);

        // Default OptimisticLock(true) bag (Tags) runs leading VersionOnly guard step, then ElementInsert.
        driver.BatchSizes.Clear();
        owner.Tags.Add("loud");
        session.Flush();

        await Assert.That(owner.Version).IsEqualTo(4);
        await Assert.That(driver.BatchSizes).IsEquivalentTo([1, 1], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReadOnlyOwnerRefusesDirtyBagAndRebaselineUnloadsIt()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(9, "t9") { Tags = ["orig"] };

        session.Add(owner);
        session.Flush();

        session.SetReadOnly(owner, true);
        owner.Tags.Add("blocked");

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read-only");

        session.SetReadOnly(owner, false);

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(((IPersistentCollection)owner.Tags).IsInitialized).IsFalse();
    }

    [Test]
    public async Task EvictDetachesElementBagWithoutAffectingInitializedReads()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(11, "t11") { Tags = ["keep"] };

        session.Add(owner);
        session.Flush();

        session.Evict(owner);

        await Assert.That(owner.Tags[0]).IsEqualTo("keep");
        await Assert.That(() => session.Initialize(owner.Tags)).Throws<ArgumentException>();
    }

    [Test]
    public async Task InitializeAcceptsValueTypeElementBag()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateFactory(driver, WriteBatching.Atomic);

        using var session = factory.OpenSession();
        var owner = new Ticket(12, "t12") { Scores = [10, 20] };

        session.Add(owner);
        session.Flush();

        session.Initialize(owner.Scores);
        await session.InitializeAsync(owner.Scores);

        await Assert.That(owner.Scores.Count).IsEqualTo(2);
    }

    [Test]
    public async Task SchemaValidationChecksElementTablesNullabilityAndNativeEnumBeforeEnumLoop()
    {
        var driver = new ScriptedDriver();
        var missingReader = new FixedSchemaReader(
            new DatabaseSchema(
                ["public"],
                [
                    Col("public", "ec_unit_tickets", "id", "int4", nullable: false),
                    Col("public", "ec_unit_tickets", "title", "text", nullable: false),
                    Col("public", "ec_unit_tickets", "version", "int4", nullable: false),
                ],
                [],
                []
            )
        );

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
            SchemaReader = missingReader,
        };
        var factory = SessionFactory.Create(provider, static catalog =>
        {
            catalog.Add<TicketPersistence, Ticket, int, TicketSnapshot>();
            catalog.AddEnumColumn(
                NativeEnumColumn.Of(
                    schema: null,
                    "ec_unit_ticket_flags",
                    "flag",
                    "ec_schema.unit_flag",
                    "A",
                    "B"
                )
            );
        });

        await Assert
            .That(async () => await factory.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        await Assert.That(missingReader.LastSchemas).Contains("ec_schema");
    }

    [Test]
    public async Task SchemaValidationFlagsNullableElementForeignKeyAndEnumLabels()
    {
        var driver = new ScriptedDriver();
        var reader = new FixedSchemaReader(
            new DatabaseSchema(
                ["public"],
                [
                    Col("public", "ec_unit_tickets", "id", "int4", nullable: false),
                    Col("public", "ec_unit_tickets", "title", "text", nullable: false),
                    Col("public", "ec_unit_tickets", "version", "int4", nullable: false),
                    Col("public", "ec_unit_ticket_tags", "ticket_id", "int4", nullable: true),
                    Col("public", "ec_unit_ticket_tags", "tag", "text", nullable: false),
                    Col("public", "ec_unit_ticket_notes", "ticket_id", "int4", nullable: false),
                    Col("public", "ec_unit_ticket_notes", "note", "text", nullable: false),
                    Col("public", "ec_unit_ticket_scores", "ticket_id", "int4", nullable: false),
                    Col("public", "ec_unit_ticket_scores", "score", "int4", nullable: false),
                    Col("public", "ec_unit_ticket_flags", "ticket_id", "int4", nullable: false),
                    Col(
                        "public",
                        "ec_unit_ticket_flags",
                        "flag",
                        "unit_flag",
                        nullable: false,
                        typeSchema: "ec_schema"
                    ),
                ],
                [new DatabaseEnumType(DatabaseTypeName.From("ec_schema", "unit_flag"), ["A"])],
                []
            )
        );

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
            SchemaReader = reader,
        };
        var factory = SessionFactory.Create(provider, static catalog =>
        {
            catalog.Add<TicketPersistence, Ticket, int, TicketSnapshot>();
            catalog.AddEnumColumn(
                NativeEnumColumn.Of(
                    schema: null,
                    "ec_unit_ticket_flags",
                    "flag",
                    "ec_schema.unit_flag",
                    "A",
                    "B"
                )
            );
        });

        var error = await Assert
            .That(async () => await factory.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        await Assert
            .That(
                error!.Mismatches.Any(m =>
                    m.Kind == SchemaMismatchKind.ColumnAllowsNull && m.Column == "ticket_id"
                )
            )
            .IsTrue();

        await Assert
            .That(
                error.Mismatches.Any(m =>
                    m.Kind == SchemaMismatchKind.EnumTypeLabels && m.Column == "flag"
                )
            )
            .IsTrue();
    }

    private static DatabaseColumn Col(
        string schema,
        string table,
        string column,
        string type,
        bool nullable,
        string typeSchema = "pg_catalog"
    ) =>
        new(
            TableName.From(schema, table),
            column,
            DatabaseTypeName.From(typeSchema, type),
            ElementType: null,
            TypeDisplay: type,
            IsNullable: nullable,
            RequiresValue: !nullable,
            IsTable: true
        );

    private static SessionFactory CreateFactory(ScriptedDriver driver, WriteBatching batching)
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = batching,
        };

        return SessionFactory.Create(provider, static catalog =>
            catalog.Add<TicketPersistence, Ticket, int, TicketSnapshot>()
        );
    }

    private sealed class FixedSchemaReader(DatabaseSchema schema) : ISchemaReader
    {
        public string LastSchemas { get; private set; } = "";

        public Task<DatabaseSchema> ReadAsync(
            DbConnection connection,
            IReadOnlyCollection<string> schemas,
            System.Threading.CancellationToken cancellationToken
        )
        {
            LastSchemas = string.Join(",", schemas);

            return Task.FromResult(schema);
        }

        public bool Stores(ColumnDefinition column, DatabaseColumn actual) => true;

        public string Describe(ColumnDefinition column) => column.ProviderType.Name;
    }

    private sealed class Ticket(int id, string title, int version = 1)
    {
        public IList<string> Tags = [];
        public IList<string> Notes = [];
        public IList<int> Scores = [];
        public IList<string> Flags = [];

        public int Id { get; } = id;

        public string Title { get; set; } = title;

        public int Version { get; set; } = version;
    }

    private readonly record struct TicketSnapshot(string Title);

    private sealed class TicketPersistence : IEntityPersistence<Ticket, int, TicketSnapshot>
    {
        private static readonly EntityShape CachedShape = EntityShape.Create(
            TableName.From("ec_unit_tickets"),
            ["id", "title", "version"],
            ["id"],
            versionColumn: "version",
            tenantColumn: null,
            tenantProviderType: null
        );

        private static readonly ColumnDefinition[] CachedDefinitions =
        [
            new("id", typeof(int), isNullable: false),
            new("title", typeof(string), isNullable: false),
            new("version", typeof(int), isNullable: false),
        ];

        private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
            [],
            [],
            [
                new ElementCollectionEdge<Ticket, string>(
                    TableName.From("ec_unit_ticket_tags"),
                    KeyColumns.Of("ticket_id"),
                    [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                    nameof(Ticket.Tags),
                    BatchSize.One,
                    static t => t.Tags,
                    static (r, o) => r.GetString(o[0]),
                    static (v, s) => s.Add(v),
                    optimisticLock: true
                ),
                new ElementCollectionEdge<Ticket, string>(
                    TableName.From("ec_unit_ticket_notes"),
                    KeyColumns.Of("ticket_id"),
                    [new ColumnDefinition("note", typeof(string), isNullable: false)],
                    nameof(Ticket.Notes),
                    BatchSize.One,
                    static t => t.Notes,
                    static (r, o) => r.GetString(o[0]),
                    static (v, s) => s.Add(v),
                    optimisticLock: false
                ),
                new ElementCollectionEdge<Ticket, int>(
                    TableName.From("ec_unit_ticket_scores"),
                    KeyColumns.Of("ticket_id"),
                    [new ColumnDefinition("score", typeof(int), isNullable: false)],
                    nameof(Ticket.Scores),
                    BatchSize.One,
                    static t => t.Scores,
                    static (r, o) => r.GetInt32(o[0]),
                    static (v, s) => s.Add(v),
                    optimisticLock: false
                ),
                new ElementCollectionEdge<Ticket, string>(
                    TableName.From("ec_unit_ticket_flags"),
                    KeyColumns.Of("ticket_id"),
                    [
                        new ColumnDefinition(
                            "flag",
                            typeof(string),
                            isNullable: false,
                            "ec_schema.unit_flag"
                        ),
                    ],
                    nameof(Ticket.Flags),
                    BatchSize.One,
                    static t => t.Flags,
                    static (r, o) => r.GetString(o[0]),
                    static (v, s) => s.AddWithDatabaseType(v, "ec_schema.unit_flag"),
                    optimisticLock: false
                ),
            ]
        );

        public static EntityShape Shape => CachedShape;

        public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => CachedDefinitions;

        public static EntityAssociations Associations => CachedAssociations;

        public static void EnsureTenant(
            Ticket entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(Ticket entity, Guid tenant) { }

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetInt32(columns[0]);

        public static Ticket Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap =>
            new(id, reader.GetString(columns[1]), reader.GetInt32(columns[2]));

        public static void Refresh<TColumns>(Ticket entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap
        {
            entity.Title = reader.GetString(columns[1]);
            entity.Version = reader.GetInt32(columns[2]);
        }

        public static void RefreshVersion<TColumns>(
            Ticket entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => entity.Version = reader.GetInt32(columns[2]);

        public static TicketSnapshot Capture(Ticket entity) => new(entity.Title);

        public static int IdOf(Ticket entity) => entity.Id;

        public static ColumnSet Changes(Ticket entity, in TicketSnapshot snapshot) =>
            string.Equals(entity.Title, snapshot.Title, StringComparison.Ordinal)
                ? default
                : default(ColumnSet).With(1);

        public static void BindId(int id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(Ticket entity, ParameterSink sink)
        {
            sink.Add(entity.Id);
            sink.Add(entity.Title);
            sink.Add(entity.Version);
        }

        public static void BindUpdate(
            Ticket entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        )
        {
            if (changes.Contains(1))
            {
                sink.Add(entity.Title);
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

        public static void BindVersion(Ticket entity, ParameterSink sink) =>
            sink.Add(entity.Version);

        public static bool MatchesRowVersion<TColumns>(
            Ticket entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => entity.Version == reader.GetInt32(columns[2]);

        public static void AdvanceVersion(Ticket entity) => entity.Version++;

        public static void AcceptGeneratedVersion(Ticket entity, uint version) { }

        public static void AcceptInsertedVersion(Ticket entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Ticket entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        )
        {
            CollectionAttachment.AttachElement(
                ref entity.Tags,
                entity,
                loaders.ElementCollection<string>(0),
                origin
            );
            CollectionAttachment.AttachElement(
                ref entity.Notes,
                entity,
                loaders.ElementCollection<string>(1),
                origin
            );
            CollectionAttachment.AttachElement(
                ref entity.Scores,
                entity,
                loaders.ElementCollection<int>(2),
                origin
            );
            CollectionAttachment.AttachElement(
                ref entity.Flags,
                entity,
                loaders.ElementCollection<string>(3),
                origin
            );
        }

        public static void CascadeCollections(Ticket entity, CollectionCascade cascade)
        {
            cascade.VisitElement(0, ref entity.Tags, entity.Id);
            cascade.VisitElement(1, ref entity.Notes, entity.Id);
            cascade.VisitElement(2, ref entity.Scores, entity.Id);
            cascade.VisitElement(3, ref entity.Flags, entity.Id);
        }

        public static void Verify() { }
    }
}
