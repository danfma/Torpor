using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions;

/// <summary>
/// What the tracker does with a nullable counter version on insert (ADR-0030, Decisions 4 and 5):
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.AcceptInsertedVersion"/> runs only once
/// the flush is accepted, before the snapshot; a failed flush leaves the member <see langword="null"/>.
/// </summary>
public sealed class CounterVersionTrackerTests
{
    [Test]
    public async Task AnAcceptedInsertFillsANullCounterOnlyAtAcceptance()
    {
        var (tracker, widget) = Tracked<CounterPersistence>();

        tracker.NextWrite(WriteKind.Insert, 0);

        // Still null while the write is pending (before AcceptWrites).
        await Assert.That(widget.Version).IsNull();

        tracker.AcceptWrites();

        await Assert.That(widget.Version).IsEqualTo(1);
        await Assert.That(widget.CapturedAtAccept).IsEqualTo(1);
    }

    [Test]
    public async Task AFailedFlushLeavesANullCounterNullAndAllowsRetry()
    {
        var (tracker, widget) = Tracked<CounterPersistence>();

        tracker.NextWrite(WriteKind.Insert, 0);
        tracker.RejectWrites();

        await Assert.That(widget.Version).IsNull();

        tracker.NextWrite(WriteKind.Insert, 0);
        tracker.AcceptWrites();

        await Assert.That(widget.Version).IsEqualTo(1);
    }

    [Test]
    public async Task AnAcceptedInsertLeavesAPreSetCounterUnchanged()
    {
        var widget = new Widget("w1") { Version = 5 };
        var tracker = NewTracker<CounterPersistence>(widget);

        tracker.NextWrite(WriteKind.Insert, 0);
        tracker.AcceptWrites();

        await Assert.That(widget.Version).IsEqualTo(5);
    }

    [Test]
    public async Task AnAcceptedInsertDoesNotCallAcceptInsertedVersionForUnversionedOrGeneratedEntities()
    {
        var unversioned = new Widget("w1");
        var unversionedTracker = NewTracker<UnversionedPersistence>(unversioned);

        unversionedTracker.NextWrite(WriteKind.Insert, 0);
        unversionedTracker.AcceptWrites();

        await Assert.That(unversioned.AcceptedInsertCalls).IsEqualTo(0);

        var generated = new Widget("w2");
        var generatedTracker = NewTracker<GeneratedVersionPersistence>(generated);
        var write = generatedTracker.NextWrite(WriteKind.Insert, 0);

        generatedTracker.VerifyReturnedVersion(write, affected: 1, returned: true, version: 42);
        generatedTracker.AcceptWrites();

        await Assert.That(generated.AcceptedInsertCalls).IsEqualTo(0);
    }

    private static (
        EntityTracker<Widget, string, WidgetSnapshot, TPersistence, NoOwnership<Widget>> Tracker,
        Widget Widget
    ) Tracked<TPersistence>()
        where TPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        var widget = new Widget("w1");

        return (NewTracker<TPersistence>(widget), widget);
    }

    private static EntityTracker<
        Widget,
        string,
        WidgetSnapshot,
        TPersistence,
        NoOwnership<Widget>
    > NewTracker<TPersistence>(Widget widget)
        where TPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        var tracker = new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            TPersistence,
            NoOwnership<Widget>
        >(
            new EntityStatements(
                TPersistence.Shape,
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional
            ),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

        tracker.Add(widget);

        return tracker;
    }

    private sealed class Widget(string id)
    {
        public string Id { get; } = id;

        public string Name { get; set; } = "";

        public int? Version { get; set; }

        public int? CapturedAtAccept { get; set; }

        public int AcceptedInsertCalls { get; set; }
    }

    private readonly record struct WidgetSnapshot(string Name);

    private sealed class CounterPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } =
            EntityShape.Create(
                TableName.From("widgets"),
                ["id", "version", "name"],
                ["id"],
                "version"
            );

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetString(columns[0]);

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap => new(id);

        public static WidgetSnapshot Capture(Widget entity)
        {
            entity.CapturedAtAccept = entity.Version;

            return new(entity.Name);
        }

        public static string IdOf(Widget entity) => entity.Id;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
            entity.Name == snapshot.Name ? default : default(ColumnSet).With(2);

        public static void BindId(string id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Widget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Widget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Widget entity) => entity.Version++;

        public static void AcceptGeneratedVersion(Widget entity, uint version) { }

        public static void AcceptInsertedVersion(Widget entity)
        {
            entity.AcceptedInsertCalls++;
            entity.Version ??= 1;
        }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class UnversionedPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("widgets"), ["id", "name"], ["id"]);

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetString(columns[0]);

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap => new(id);

        public static WidgetSnapshot Capture(Widget entity) => new(entity.Name);

        public static string IdOf(Widget entity) => entity.Id;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
            entity.Name == snapshot.Name ? default : default(ColumnSet).With(1);

        public static void BindId(string id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Widget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Widget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Widget entity) { }

        public static void AcceptGeneratedVersion(Widget entity, uint version) { }

        public static void AcceptInsertedVersion(Widget entity) => entity.AcceptedInsertCalls++;

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class GeneratedVersionPersistence
        : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } =
            EntityShape.Create(
                TableName.From("widgets"),
                ["id", "xmin", "name"],
                ["id"],
                "xmin",
                tenantColumn: null,
                tenantProviderType: null,
                versionGenerated: true
            );

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetString(columns[0]);

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap => new(id);

        public static WidgetSnapshot Capture(Widget entity) => new(entity.Name);

        public static string IdOf(Widget entity) => entity.Id;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
            entity.Name == snapshot.Name ? default : default(ColumnSet).With(2);

        public static void BindId(string id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Widget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Widget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Widget entity) { }

        public static void AcceptGeneratedVersion(Widget entity, uint version) { }

        public static void AcceptInsertedVersion(Widget entity) => entity.AcceptedInsertCalls++;

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }
}
