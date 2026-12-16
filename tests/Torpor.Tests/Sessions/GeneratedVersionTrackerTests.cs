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
/// What the tracker does with the version a write returns (ADR-0016, Decision 3), over a
/// hand-written persistence: it keeps the value until the flush is accepted, hands it to the entity
/// then, and never lets a value of one flush stand for a write of another.
/// </summary>
public sealed class GeneratedVersionTrackerTests
{
    [Test]
    public async Task AnAcceptedInsertHandsTheReturnedVersionToTheEntityOnlyThen()
    {
        var (tracker, widget) = Tracked();
        var write = tracker.NextWrite(WriteKind.Insert, 0);

        tracker.VerifyReturnedVersion(write, affected: 1, returned: true, version: 41);

        await Assert.That(widget.RowVersion).IsEqualTo(0u);

        tracker.AcceptWrites();

        await Assert.That(widget.RowVersion).IsEqualTo(41u);
    }

    [Test]
    public async Task AnAcceptedWriteWhoseVersionWasNeverStoredIsADefectOfTheExecution()
    {
        var (tracker, widget) = Tracked();

        tracker.NextWrite(WriteKind.Insert, 0);

        await Assert
            .That(() => tracker.AcceptWrites())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not read versions");

        await Assert.That(widget.RowVersion).IsEqualTo(0u);
    }

    [Test]
    public async Task ADefectIsReportedBeforeAnyEntryOfTheTypeIsSettled()
    {
        var (tracker, first) = Tracked();
        var second = new Widget("w2");

        tracker.Add(second);

        var firstWrite = tracker.NextWrite(WriteKind.Insert, 0);

        tracker.NextWrite(WriteKind.Insert, firstWrite.Index + 1);
        tracker.VerifyReturnedVersion(firstWrite, affected: 1, returned: true, version: 41);

        await Assert.That(() => tracker.AcceptWrites()).Throws<InvalidOperationException>();

        // The first entry had its version, yet it was not accepted ahead of the defective one.
        await Assert.That(first.RowVersion).IsEqualTo(0u);
        await Assert.That(second.RowVersion).IsEqualTo(0u);
    }

    [Test]
    public async Task AVersionStoredForAFlushThatFailedIsNotTakenByTheNextOne()
    {
        var (tracker, widget) = Tracked();
        var write = tracker.NextWrite(WriteKind.Insert, 0);

        tracker.VerifyReturnedVersion(write, affected: 1, returned: true, version: 41);
        tracker.RejectWrites();

        tracker.NextWrite(WriteKind.Insert, 0);

        await Assert.That(() => tracker.AcceptWrites()).Throws<InvalidOperationException>();

        await Assert.That(widget.RowVersion).IsEqualTo(0u);
    }

    [Test]
    public async Task AVersionAcceptedWithAFlushIsNotTakenByTheNextUpdate()
    {
        var (tracker, widget) = Tracked();

        tracker.VerifyReturnedVersion(
            tracker.NextWrite(WriteKind.Insert, 0),
            affected: 1,
            returned: true,
            version: 41
        );

        tracker.AcceptWrites();
        widget.Name = "renamed";
        tracker.NextWrite(WriteKind.Update, 0);

        await Assert.That(() => tracker.AcceptWrites()).Throws<InvalidOperationException>();
        await Assert.That(widget.RowVersion).IsEqualTo(41u);
    }

    [Test]
    public async Task AWriteThatReturnedNoVersionNamesTheEntityAndStoresNothing()
    {
        var (tracker, widget) = Tracked();
        var write = tracker.NextWrite(WriteKind.Insert, 0);

        await Assert
            .That(() =>
                tracker.VerifyReturnedVersion(write, affected: 1, returned: false, version: 0)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Widget))
            .And.HasMessageContaining("returned no generated version");

        await Assert.That(widget.RowVersion).IsEqualTo(0u);
    }

    [Test]
    public async Task OnlyInsertsAndUpdatesReturnAVersion()
    {
        var (tracker, _) = Tracked();

        await Assert.That(tracker.ReturnsVersion(WriteKind.Insert)).IsTrue();
        await Assert.That(tracker.ReturnsVersion(WriteKind.Update)).IsTrue();
        await Assert.That(tracker.ReturnsVersion(WriteKind.Delete)).IsFalse();
        await Assert.That(tracker.HasGeneratedVersion).IsTrue();
    }

    private static (
        EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            GeneratedPersistence,
            NoOwnership<Widget>
        > Tracker,
        Widget Widget
    ) Tracked()
    {
        var tracker = new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            GeneratedPersistence,
            NoOwnership<Widget>
        >(
            new EntityStatements(
                GeneratedPersistence.Shape,
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional
            ),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

        var widget = new Widget("w1");

        tracker.Add(widget);

        return (tracker, widget);
    }

    private sealed class Widget(string id)
    {
        public string Id { get; } = id;

        public string Name { get; set; } = "";

        public uint RowVersion { get; set; }
    }

    private readonly record struct WidgetSnapshot(string Name);

    /// <summary>A hand-written persistence whose version is generated by the database.</summary>
    private sealed class GeneratedPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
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

        public static void AcceptGeneratedVersion(Widget entity, uint version) =>
            entity.RowVersion = version;

        public static void AcceptInsertedVersion(Widget entity) { }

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
