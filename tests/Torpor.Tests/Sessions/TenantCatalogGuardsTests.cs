using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

public sealed class TenantCatalogGuardsTests
{
    [Test]
    public async Task TenantAssociationCannotReuseOwnershipColumnAtFactoryBuild()
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new Torpor.Tests.Sql.Providers.NoopBinder(),
            new ScriptedDataSource(new())
        );

        await Assert
            .That(() => SessionFactory.Create(provider, catalog =>
                {
                    catalog.Add<
                        DeferredPersistence<TenantColumnAssociation>,
                        TenantWidget,
                        int,
                        TenantWidgetSnapshot
                    >();
                    catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>();
                }))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("cannot use column 'tenant_id'");
    }

    [Test]
    public async Task AReferenceFieldOfAnotherTargetIsRefusedWhenTheModelIsBuilt()
    {
        await Assert
            .That(() =>
                new EntityModel<
                    TenantWidget,
                    int,
                    TenantWidgetSnapshot,
                    DeferredPersistence<FieldOfAnotherTarget>
                >()
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("must read the target of its edge");
    }

    [Test]
    public async Task AReferenceFieldOfAnotherOwnerIsRefusedWhenTheFactoryIsBuilt()
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new Torpor.Tests.Sql.Providers.NoopBinder(),
            new ScriptedDataSource(new())
        );

        await Assert
            .That(() =>
                SessionFactory.Create(provider, static catalog =>
                    catalog.Add<
                        DeferredPersistence<FieldOfAnotherOwner>,
                        TenantWidget,
                        int,
                        TenantWidgetSnapshot
                    >()
                )
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("not the entity or one of its registered subclasses");
    }

    [Test]
    public async Task AReferenceFieldKeyedByAnotherIdentifierThanTheTargetsIsRefusedWhenTheCatalogBuilds()
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new Torpor.Tests.Sql.Providers.NoopBinder(),
            new ScriptedDataSource(new())
        );

        await Assert
            .That(() => SessionFactory.Create(provider, catalog =>
                {
                    catalog.Add<
                        DeferredPersistence<FieldKeyedByAnotherIdentifier>,
                        TenantWidget,
                        int,
                        TenantWidgetSnapshot
                    >();
                    catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>();
                }))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("is keyed by 'System.Int32'")
            .And.WithMessageContaining("is identified by 'System.String'");
    }

    [Test]
    public async Task AFullReferenceToATargetWithACompositeKeyIsAllowedWhenTheCatalogBuilds()
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new Torpor.Tests.Sql.Providers.NoopBinder(),
            new ScriptedDataSource(new())
        );

        await Assert
            .That(() => SessionFactory.Create(provider, catalog =>
                {
                    catalog.Add<
                        DeferredPersistence<FieldToAWidget>,
                        TenantWidget,
                        int,
                        TenantWidgetSnapshot
                    >();
                    catalog.Add<CompositeTargetPersistence, Widget, string, WidgetSnapshot>();
                }))
            .ThrowsNothing();
    }

    [Test]
    public async Task OwnershipColumnIsMatchedByExactNameAsTheShapeResolvesIt()
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new Torpor.Tests.Sql.Providers.NoopBinder(),
            new ScriptedDataSource(new())
        );

        // The shape resolves its tenant column by exact name: "TENANT_ID" is not "tenant_id".
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("tenant_widgets"),
                    ["id", "tenant_id", "name"],
                    ["id"],
                    null,
                    "TENANT_ID",
                    typeof(Guid)
                )
            )
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("Tenant column 'TENANT_ID'");

        // The catalog follows the same rule, so it does not take that name for the tenant column.
        var factory = SessionFactory.Create(provider, catalog =>
        {
            catalog.Add<
                DeferredPersistence<UpperTenantColumnAssociation>,
                TenantWidget,
                int,
                TenantWidgetSnapshot
            >();
            catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>();
        });

        await Assert.That(factory.RequiresTenant).IsTrue();
    }

    [Test]
    public async Task CaseOnlyVariantOfTheOwnershipColumnCannotBeAnotherColumnOfTheShape()
    {
        // What makes the exact comparison complete: a table cannot declare a foreign key column
        // that differs from its tenant column only in letter case.
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("tenant_widgets"),
                    ["id", "tenant_id", "TENANT_ID"],
                    ["id"],
                    null,
                    "tenant_id",
                    typeof(Guid)
                )
            )
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("'tenant_id' and 'TENANT_ID', which differ only in letter case");
    }

    [Test]
    public async Task UnscopedTrackerCannotBypassTenantOwnership()
    {
        await Assert
            .That(() =>
                new Torpor.Sessions.Tracking.EntityTracker<
                    TenantWidget,
                    int,
                    TenantWidgetSnapshot,
                    TenantWidgetPersistence,
                    Torpor.Sessions.Tracking.NoOwnership<TenantWidget>
                >(
                    Widgets.Statements(TenantWidgetPersistence.Shape),
                    0,
                    AssociationLoaders.None,
                    default
                )
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("tenant");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantAssociationsPermitTrackerCreationWithoutIo(bool collection)
    {
        var driver = new ScriptedDriver();
        var factory = TenantOpeningTests.CreateFactory(driver);
        using var session = factory.OpenSession(
            Torpor.Sessions.MultiTenancy.TenantIdentifier.From(Guid.NewGuid())
        );
        var model = Model(collection);

        model.CreateTracker(Widgets.Statements(model.Shape), 0, (ILoaderSession)session);

        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task TrackerReadsTenantFromLoaderPortWithoutPublicSessionDowncast()
    {
        var tenant = Torpor.Sessions.MultiTenancy.TenantIdentifier.From(Guid.NewGuid());
        var model =
            new EntityModel<TenantWidget, int, TenantWidgetSnapshot, TenantWidgetPersistence>();
        var tracker = model.CreateTracker(
            Widgets.Statements(model.Shape),
            0,
            new NoLoaderSession { TenantIdentifier = tenant }
        );
        var entity = new TenantWidget(8, default, "port");

        tracker.Add(entity);

        await Assert.That(entity.Tenant).IsEqualTo(tenant.Value);
    }

    private static EntityModel<TenantWidget, int> Model(bool collection) =>
        collection
            ? new EntityModel<
                TenantWidget,
                int,
                TenantWidgetSnapshot,
                DeferredPersistence<CollectionAssociation>
            >()
            : new EntityModel<
                TenantWidget,
                int,
                TenantWidgetSnapshot,
                DeferredPersistence<ReferenceAssociation>
            >();

    private interface IAssociation
    {
        static abstract EntityAssociations Edges { get; }
    }

    private readonly struct ReferenceAssociation : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(Widget), "name")]);
    }

    private readonly struct FieldOfAnotherOwner : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([
                ManyToOneEdge.Reference(
                    typeof(Widget),
                    "name",
                    ReferenceField.For<Widget, Widget, string>(
                        static (Widget _, [MaybeNullWhen(false)] out string key) =>
                        {
                            key = null;

                            return false;
                        },
                        static (_, _) => { }
                    )
                ),
            ]);
    }

    private readonly struct FieldOfAnotherTarget : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([
                ManyToOneEdge.Reference(
                    typeof(Widget),
                    "name",
                    ReferenceField.For<TenantWidget, TenantWidget, int>(
                        static (TenantWidget _, out int key) =>
                        {
                            key = 0;

                            return false;
                        },
                        static (_, _) => { }
                    )
                ),
            ]);
    }

    private readonly struct FieldToAWidget : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([
                ManyToOneEdge.Reference(
                    typeof(Widget),
                    KeyColumns.Of("name", "line"),
                    ReferenceField.For<TenantWidget, Widget, string>(
                        static (TenantWidget _, [MaybeNullWhen(false)] out string key) =>
                        {
                            key = null;

                            return false;
                        },
                        static (_, _) => { }
                    )
                ),
            ]);
    }

    private readonly struct FieldKeyedByAnotherIdentifier : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([
                ManyToOneEdge.Reference(
                    typeof(Widget),
                    "name",
                    ReferenceField.For<TenantWidget, Widget, int>(
                        static (TenantWidget _, out int key) =>
                        {
                            key = 0;

                            return false;
                        },
                        static (_, _) => { }
                    )
                ),
            ]);
    }

    private readonly struct TenantColumnAssociation : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(Widget), "tenant_id")]);
    }

    private readonly struct UpperTenantColumnAssociation : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(Widget), "TENANT_ID")]);
    }

    private readonly struct CollectionAssociation : IAssociation
    {
        public static EntityAssociations Edges =>
            EntityAssociations.Create(
                [],
                [
                    new(
                        typeof(Widget),
                        "owner_id",
                        Cascade.All,
                        "_children",
                        Torpor.Sessions.Associations.BatchSize.One,
                        Torpor.Sessions.Associations.CollectionFieldReader.For<
                            TenantWidget,
                            Widget
                        >(static _ => new System.Collections.Generic.List<Widget>())
                    ),
                ]
            );
    }

    private sealed class DeferredPersistence<TAssociation>
        : IEntityPersistence<TenantWidget, int, TenantWidgetSnapshot>
        where TAssociation : struct, IAssociation
    {
        public static EntityShape Shape => TenantWidgetPersistence.Shape;
        public static EntityAssociations Associations => TAssociation.Edges;

        public static void FillTenant(TenantWidget entity, Guid tenant) =>
            TenantWidgetPersistence.FillTenant(entity, tenant);

        public static void EnsureTenant(
            TenantWidget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) => TenantWidgetPersistence.EnsureTenant(entity, tenant, assignment, operation);

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => TenantWidgetPersistence.ReadId(reader, columns);

        public static TenantWidget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap =>
            TenantWidgetPersistence.Hydrate(reader, columns, id);

        public static TenantWidgetSnapshot Capture(TenantWidget entity) =>
            TenantWidgetPersistence.Capture(entity);

        public static int IdOf(TenantWidget entity) => entity.Id;

        public static ColumnSet Changes(TenantWidget entity, in TenantWidgetSnapshot snapshot) =>
            TenantWidgetPersistence.Changes(entity, snapshot);

        public static void BindId(int id, ParameterSink sink) =>
            TenantWidgetPersistence.BindId(id, sink);

        public static void BindInsert(TenantWidget entity, ParameterSink sink) =>
            TenantWidgetPersistence.BindInsert(entity, sink);

        public static void BindUpdate(
            TenantWidget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) => TenantWidgetPersistence.BindUpdate(entity, changes, version, sink);

        public static void BindVersion(TenantWidget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(
            TenantWidget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            TenantWidget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            TenantWidget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(TenantWidget entity) { }

        public static void AcceptGeneratedVersion(TenantWidget entity, uint version) { }

        public static void AcceptInsertedVersion(TenantWidget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            TenantWidget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) => throw new InvalidOperationException("Attachment must not run.");

        public static void CascadeCollections(TenantWidget entity, CollectionCascade cascade) =>
            throw new InvalidOperationException("Cascade must not run.");

        public static void Verify() { }
    }

    private sealed class CompositeTargetPersistence
        : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("widgets"), ["id", "line", "name"], ["id", "line"]);
        public static EntityAssociations Associations => EntityAssociations.None;

        public static void FillTenant(Widget entity, Guid tenant) =>
            WidgetPersistence.FillTenant(entity, tenant);

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) => WidgetPersistence.EnsureTenant(entity, tenant, assignment, operation);

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => WidgetPersistence.ReadId(reader, columns);

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap => WidgetPersistence.Hydrate(reader, columns, id);

        public static WidgetSnapshot Capture(Widget entity) => WidgetPersistence.Capture(entity);

        public static string IdOf(Widget entity) => WidgetPersistence.IdOf(entity);

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
            WidgetPersistence.Changes(entity, snapshot);

        public static void BindId(string id, ParameterSink sink) =>
            WidgetPersistence.BindId(id, sink);

        public static void BindInsert(Widget entity, ParameterSink sink) =>
            WidgetPersistence.BindInsert(entity, sink);

        public static void BindUpdate(
            Widget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) => WidgetPersistence.BindUpdate(entity, changes, version, sink);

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

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) => throw new InvalidOperationException("Attachment must not run.");

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) =>
            throw new InvalidOperationException("Cascade must not run.");

        public static void Verify() { }
    }
}
