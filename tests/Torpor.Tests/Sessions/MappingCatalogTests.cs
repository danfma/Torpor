using System;
using System.Data.Common;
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
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

public sealed class MappingCatalogTests
{
    [Test]
    public async Task RegistersAndFindsAnEntity()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        var model = catalog.Models[EntitySlot<Widget>.Index];

        await Assert
            .That(model)
            .IsTypeOf<EntityModel<Widget, int, WidgetSnapshot, WidgetPersistence>>();
        await Assert.That(model!.Shape.Table).IsEqualTo(TableName.From("widgets"));
        await Assert.That(model.EntityName).Contains(nameof(Widget));
        await Assert
            .That(Compile(catalog).CreateTracker<Widget, int>(Fakes.NoLoaderSession.Instance))
            .IsNotNull();
    }

    [Test]
    public async Task ReportsAnUnregisteredEntityAsMissing()
    {
        var compiled = Compile(new MappingCatalog());

        await Assert
            .That(() => compiled.CreateTracker<Gadget, int>(Fakes.NoLoaderSession.Instance))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping");
    }

    [Test]
    public async Task CatalogsDoNotShareRegistrations()
    {
        new MappingCatalog().Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        var compiled = Compile(new MappingCatalog());

        await Assert
            .That(() => compiled.CreateTracker<Widget, int>(Fakes.NoLoaderSession.Instance))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping");
    }

    [Test]
    public async Task RejectsDuplicateRegistrationNamingTheEntity()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        await Assert
            .That(() => catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(typeof(Widget).FullName!)
            .And.WithMessageContaining(typeof(WidgetPersistence).FullName!)
            .And.WithMessageContaining("already registered");
    }

    [Test]
    public async Task ChecksForADuplicateBeforeBuildingTheModel()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        // The shape of this persistence throws, so reaching it would hide the duplicate error.
        await Assert
            .That(() => catalog.Add<UnreachableShapePersistence, Widget, int, WidgetSnapshot>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already registered");
    }

    [Test]
    public async Task RejectsANullShape()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.Add<NullShapePersistence, Gadget, int, WidgetSnapshot>())
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task NamesBothIdentifierTypesWithTheirNamespaces()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        var compiled = Compile(catalog);

        await Assert
            .That(() => compiled.CreateTracker<Widget, Guid>(Fakes.NoLoaderSession.Instance))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'System.Int32'")
            .And.WithMessageContaining("'System.Guid'");
    }

    [Test]
    public async Task RegistersManyEntitiesWhoseSlotsGrowTheTable()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();
        catalog.Add<GadgetPersistence, Gadget, int, WidgetSnapshot>();
        catalog.Add<SprocketPersistence, Sprocket, int, WidgetSnapshot>();

        var compiled = Compile(catalog);

        await Assert
            .That(compiled.CreateTracker<Widget, int>(Fakes.NoLoaderSession.Instance))
            .IsNotNull();
        await Assert
            .That(compiled.CreateTracker<Gadget, int>(Fakes.NoLoaderSession.Instance))
            .IsNotNull();
        await Assert
            .That(compiled.CreateTracker<Sprocket, int>(Fakes.NoLoaderSession.Instance))
            .IsNotNull();
    }

    [Test]
    public async Task RejectsAWrongIdentifierTypeNamingTheExpectedOne()
    {
        var catalog = new MappingCatalog();

        catalog.Add<WidgetPersistence, Widget, int, WidgetSnapshot>();

        var compiled = Compile(catalog);

        await Assert
            .That(() => compiled.CreateTracker<Widget, Guid>(Fakes.NoLoaderSession.Instance))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Int32");
    }

    [Test]
    public async Task VerifiesThroughTheClosedPersistence()
    {
        var catalog = new MappingCatalog();

        catalog.Add<GizmoPersistence, Gizmo, int, WidgetSnapshot>();

        var before = GizmoPersistence.VerifyCalls;

        Compile(catalog);

        await Assert.That(GizmoPersistence.VerifyCalls - before).IsEqualTo(1);
    }

    private static CompiledCatalog Compile(MappingCatalog catalog) =>
        CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

    private sealed class Widget;

    private sealed class Gadget;

    private sealed class Sprocket;

    private sealed class Gizmo;

    private readonly struct WidgetSnapshot;

    private sealed class UnreachableShapePersistence
        : IEntityPersistence<Widget, int, WidgetSnapshot>
    {
        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape => throw new InvalidOperationException("shape built");

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Widget entity) => default;

        public static int IdOf(Widget entity) => 0;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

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

        public static void AcceptInsertedVersion(Widget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class NullShapePersistence : IEntityPersistence<Gadget, int, WidgetSnapshot>
    {
        public static void FillTenant(Gadget entity, Guid tenant) { }

        public static void EnsureTenant(
            Gadget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape => null!;

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Gadget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Gadget entity) => default;

        public static int IdOf(Gadget entity) => 0;

        public static ColumnSet Changes(Gadget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Gadget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Gadget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Gadget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Gadget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Gadget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Gadget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Gadget entity) { }

        public static void AcceptGeneratedVersion(Gadget entity, uint version) { }

        public static void AcceptInsertedVersion(Gadget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Gadget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Gadget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class GadgetPersistence : IEntityPersistence<Gadget, int, WidgetSnapshot>
    {
        public static void FillTenant(Gadget entity, Guid tenant) { }

        public static void EnsureTenant(
            Gadget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("gadgets"), ["id"], ["id"]);

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Gadget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Gadget entity) => default;

        public static int IdOf(Gadget entity) => 0;

        public static ColumnSet Changes(Gadget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Gadget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Gadget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Gadget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Gadget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Gadget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Gadget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Gadget entity) { }

        public static void AcceptGeneratedVersion(Gadget entity, uint version) { }

        public static void AcceptInsertedVersion(Gadget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Gadget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Gadget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class SprocketPersistence : IEntityPersistence<Sprocket, int, WidgetSnapshot>
    {
        public static void FillTenant(Sprocket entity, Guid tenant) { }

        public static void EnsureTenant(
            Sprocket entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("sprockets"), ["id"], ["id"]);

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Sprocket Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Sprocket entity) => default;

        public static int IdOf(Sprocket entity) => 0;

        public static ColumnSet Changes(Sprocket entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Sprocket entity, ParameterSink sink) { }

        public static void BindUpdate(
            Sprocket entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Sprocket entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Sprocket entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Sprocket entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Sprocket entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Sprocket entity) { }

        public static void AcceptGeneratedVersion(Sprocket entity, uint version) { }

        public static void AcceptInsertedVersion(Sprocket entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Sprocket entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Sprocket entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    private sealed class WidgetPersistence : IEntityPersistence<Widget, int, WidgetSnapshot>
    {
        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("widgets"), ["id"], ["id"]);

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Widget entity) => default;

        public static int IdOf(Widget entity) => 0;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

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

        public static void AcceptInsertedVersion(Widget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }

    /// <summary>Counts its verifications; only <see cref="VerifiesThroughTheClosedPersistence"/> compiles it.</summary>
    private sealed class GizmoPersistence : IEntityPersistence<Gizmo, int, WidgetSnapshot>
    {
        public static void FillTenant(Gizmo entity, Guid tenant) { }

        public static void EnsureTenant(
            Gizmo entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        private static int _verifyCalls;

        public static int VerifyCalls => Volatile.Read(ref _verifyCalls);

        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("gizmos"), ["id"], ["id"]);

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static Gizmo Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static WidgetSnapshot Capture(Gizmo entity) => default;

        public static int IdOf(Gizmo entity) => 0;

        public static ColumnSet Changes(Gizmo entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(Gizmo entity, ParameterSink sink) { }

        public static void BindUpdate(
            Gizmo entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Gizmo entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Gizmo entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Gizmo entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Gizmo entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Gizmo entity) { }

        public static void AcceptGeneratedVersion(Gizmo entity, uint version) { }

        public static void AcceptInsertedVersion(Gizmo entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Gizmo entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Gizmo entity, CollectionCascade cascade) { }

        public static void Verify() => Interlocked.Increment(ref _verifyCalls);
    }
}
