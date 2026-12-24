using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins zero extra allocation on a clean flush of unmodified owners that carry element collections
/// (ADR-0036, Slice 5).
/// </summary>
[NotInParallel]
public sealed class ElementCollectionAllocationTests
{
    private const int OwnerCount = 128;

    [Test]
    public async Task CleanFlushOfUnmodifiedElementCollectionOwnersAllocatesZeroBytes()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, RecordsEvents = false };
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
        };
        var factory = SessionFactory.Create(provider, static catalog =>
            catalog.Add<OwnerPersistence, Owner, int, OwnerSnapshot>()
        );

        using var session = factory.OpenSession();

        for (var id = 1; id <= OwnerCount; id++)
        {
            var owner = new Owner(id, $"item-{id}");

            session.Add(owner);
        }

        session.Flush();

        // Warm-up clean flush.
        session.Flush();

        var allocated = FlushMeter.BytesAllocatedBy(session.Flush);

        await Assert.That(allocated).IsEqualTo(0);
    }

    /// <summary>
    /// What a lazy read of one element list allocates, the driver's command and reader included:
    /// a bag records nothing when it loads, so the figure is the one from before a replaced list
    /// could be given back (ADR-0036, Decision 2).
    /// </summary>
    [Test]
    public async Task LoadingAnElementListAllocatesNoRecordOfIt()
    {
        BytesPerLoad();

        var perLoad = Math.Min(BytesPerLoad(), BytesPerLoad());

        // Within less than the smallest record a load could add, a weak table entry of about 40 B.
        await Assert.That(perLoad).IsEqualTo(BytesPerElementListLoad).Within(16L);
    }

#if NET11_0_OR_GREATER
    private const long BytesPerElementListLoad = 960;
#else
    private const long BytesPerElementListLoad = 1040;
#endif

    private static long BytesPerLoad()
    {
        var driver = new ScriptedDriver { RecordsEvents = false };
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        );
        var factory = SessionFactory.Create(provider, static catalog =>
            catalog.Add<OwnerPersistence, Owner, int, OwnerSnapshot>()
        );
        using var owners = new DataTable();

        owners.Columns.Add("id", typeof(int));
        owners.Columns.Add("name", typeof(string));
        owners.Rows.Add(0, "item");

        using var session = factory.OpenSession();
        var loaded = new Owner[OwnerCount];

        for (var id = 0; id < OwnerCount; id++)
        {
            owners.Rows[0][0] = id;
            driver.ReaderFor = _ => owners.CreateDataReader();
            loaded[id] = session.Get<Owner, int>(id)!;
        }

        using var tags = new DataTable();

        tags.Columns.Add("tag", typeof(string));
        tags.Rows.Add("a");
        driver.ReaderFor = _ => tags.CreateDataReader();

        var bytes = FlushMeter.BytesAllocatedBy(() =>
        {
            foreach (var owner in loaded)
            {
                _ = owner.Tags.Count;
            }
        });

        return bytes / OwnerCount;
    }

    private sealed class Owner(int id, string name)
    {
        public IList<string> Tags = [];

        public int Id { get; } = id;

        public string Name { get; set; } = name;
    }

    private readonly record struct OwnerSnapshot(string Name);

    private sealed class OwnerPersistence : IEntityPersistence<Owner, int, OwnerSnapshot>
    {
        private static readonly EntityShape CachedShape = EntityShape.Create(
            TableName.From("elem_alloc_owners"),
            ["id", "name"],
            ["id"]
        );

        private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
            [],
            [],
            [
                new ElementCollectionEdge<Owner, string>(
                    TableName.From("elem_alloc_owner_tags"),
                    KeyColumns.Of("owner_id"),
                    [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                    "Tags",
                    BatchSize.One,
                    static owner => owner.Tags,
                    static (reader, ordinals) => reader.GetString(ordinals[0]),
                    static (value, sink) => sink.Add(value)
                ),
            ]
        );

        public static EntityShape Shape => CachedShape;

        public static EntityAssociations Associations => CachedAssociations;

        public static void EnsureTenant(
            Owner entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(Owner entity, Guid tenant) { }

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetInt32(columns[0]);

        public static Owner Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new(id, reader.GetString(columns[1]));

        public static void Refresh<TColumns>(Owner entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => entity.Name = reader.GetString(columns[1]);

        public static void RefreshVersion<TColumns>(
            Owner entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => throw new InvalidOperationException();

        public static OwnerSnapshot Capture(Owner entity) => new(entity.Name);

        public static int IdOf(Owner entity) => entity.Id;

        public static ColumnSet Changes(Owner entity, in OwnerSnapshot snapshot) =>
            string.Equals(entity.Name, snapshot.Name, StringComparison.Ordinal)
                ? default
                : default(ColumnSet).With(1);

        public static void BindId(int id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(Owner entity, ParameterSink sink)
        {
            sink.Add(entity.Id);
            sink.Add(entity.Name);
        }

        public static void BindUpdate(
            Owner entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        )
        {
            if (changes.Contains(1))
            {
                sink.Add(entity.Name);
            }

            sink.Add(entity.Id);
        }

        public static void BindVersion(Owner entity, ParameterSink sink) { }

        public static bool MatchesRowVersion<TColumns>(
            Owner entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Owner entity) { }

        public static void AcceptGeneratedVersion(Owner entity, uint version) { }

        public static void AcceptInsertedVersion(Owner entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Owner entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) =>
            CollectionAttachment.AttachElement(
                ref entity.Tags,
                entity,
                loaders.ElementCollection<string>(0),
                origin
            );

        public static void CascadeCollections(Owner entity, CollectionCascade cascade) =>
            cascade.VisitElement(0, ref entity.Tags, entity.Id);

        public static void Verify() { }
    }
}
