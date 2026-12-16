using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

public sealed class TenantOpeningTests
{
    [Test]
    public async Task ExplicitColumnOptionRequiresTenantWithoutScopedMappings()
    {
        var driver = new ScriptedDriver();
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.None,
        };
        var factory = SessionFactory.Create(provider, _ => { }, TenantIsolation.Column);

        await Assert.That(factory.RequiresTenant).IsTrue();
        await Assert.That(() => factory.OpenSession()).ThrowsExactly<InvalidOperationException>();

        using var tenant = factory.OpenSession(TenantIdentifier.From(Guid.NewGuid()));
        using var global = factory.OpenSession(TenantScope.Global);

        await Assert.That(tenant.TenantIdentifier).IsNotNull();
        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(driver.ConnectionsCreated).IsEqualTo(0);
    }

    [Test]
    public async Task InvalidTenantIsRejected()
    {
        await Assert
            .That(() => TenantIdentifier.From(Guid.Empty))
            .ThrowsExactly<ArgumentException>();

        var factory = CreateFactory(new ScriptedDriver());

        await Assert
            .That(() => factory.OpenSession(default(TenantIdentifier)))
            .ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task NonTenantFactoryRefusesAnUnisolatedTenant()
    {
        var factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(new())
            ),
            _ => { }
        );

        using var global = factory.OpenSession();

        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert
            .That(() => factory.OpenSession(TenantIdentifier.From(Guid.NewGuid())))
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task TenantCannotChangeWithinSession()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var factory = CreateFactory(new());
        using var session = factory.OpenSession(tenant);

        await Assert.That(factory.RequiresTenant).IsTrue();
        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
    }

    [Test]
    public async Task TenantIsRequiredAtOpen()
    {
        var driver = new ScriptedDriver();
        var factory = CreateFactory(driver);

        await Assert
            .That(() => factory.OpenSession())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("tenant");

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(0);
    }

    internal static SessionFactory CreateFactory(ScriptedDriver driver) =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(driver)
            )
            {
                WriteBatching = WriteBatching.None,
            },
            catalog =>
                catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>()
        );
}

internal sealed class TenantWidget(int id, Guid tenant, string name)
{
    public int Id { get; } = id;
    public Guid Tenant { get; set; } = tenant;
    public string Name { get; set; } = name;
    public int OwnershipChecks { get; set; }
}

internal readonly record struct TenantWidgetSnapshot(string Name);

internal sealed class TenantWidgetPersistence
    : IEntityPersistence<TenantWidget, int, TenantWidgetSnapshot>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            TableName.From("tenant_widgets"),
            ["id", "tenant_id", "name"],
            ["id"],
            null,
            "tenant_id",
            typeof(Guid)
        );
    public static EntityAssociations Associations => EntityAssociations.None;

    public static void FillTenant(TenantWidget entity, Guid tenant)
    {
        if (entity.Tenant == Guid.Empty)
        {
            entity.Tenant = tenant;
        }
    }

    public static void EnsureTenant(
        TenantWidget entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    )
    {
        entity.OwnershipChecks++;

        if (entity.Tenant == Guid.Empty && assignment.HasFlag(TenantAssignment.AcceptUnset))
        {
            return;
        }

        if (entity.Tenant != tenant)
        {
            throw new TenantMismatchException(typeof(TenantWidget), entity.Id, operation);
        }
    }

    public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetInt32(columns[0]);

    public static TenantWidget Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
        where TColumns : struct, IColumnMap =>
        new(id, reader.GetGuid(columns[1]), reader.GetString(columns[2]));

    public static TenantWidgetSnapshot Capture(TenantWidget entity) => new(entity.Name);

    public static int IdOf(TenantWidget entity) => entity.Id;

    public static ColumnSet Changes(TenantWidget entity, in TenantWidgetSnapshot snapshot) =>
        entity.Name == snapshot.Name ? default : default(ColumnSet).With(2);

    public static void BindId(int id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(TenantWidget entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(entity.Tenant);
        sink.Add(entity.Name);
    }

    public static void BindUpdate(
        TenantWidget entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        sink.Add(entity.Name);
        sink.Add(entity.Id);
    }

    public static void BindVersion(TenantWidget entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(TenantWidget entity, DbDataReader reader, TColumns columns)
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
    ) { }

    public static void CascadeCollections(TenantWidget entity, CollectionCascade cascade) { }

    public static void Verify() { }
}
