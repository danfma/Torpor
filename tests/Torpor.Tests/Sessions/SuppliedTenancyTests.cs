using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>
/// ADR-0018, Decisions 2 and 7: a supplied connection combines with the column model and with no
/// tenancy, and is refused under database routing before any route is resolved, for every scope.
/// </summary>
public sealed class SuppliedTenancyTests
{
    private static readonly TenantIdentifier Tenant = TenantIdentifier.From(
        Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")
    );

    [Test]
    public async Task RoutingRefusesASuppliedConnectionForATenantWithoutResolvingTheRoute()
    {
        var (factory, routes, connection, transaction) = Routed();

        await Assert
            .That(() =>
                factory
                    .WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .Tenant(Tenant)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "cannot use a supplied connection with TenantIsolation.Database"
            );

        await Assert.That(routes.Resolutions).IsEqualTo(0);
    }

    [Test]
    public async Task RoutingRefusesASuppliedConnectionForTheGlobalScopeToo()
    {
        var (factory, routes, connection, transaction) = Routed();

        await Assert
            .That(() =>
                factory
                    .WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .Tenant(TenantScope.Global)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "cannot use a supplied connection with TenantIsolation.Database"
            );

        await Assert.That(routes.Resolutions).IsEqualTo(0);
    }

    [Test]
    public async Task BothOrNeitherIsCheckedBeforeRouting()
    {
        var (factory, routes, connection, _) = Routed();

        await Assert
            .That(() => factory.WithOptions().Connection(connection).OpenSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Supply both the connection and its transaction");

        await Assert.That(routes.Resolutions).IsEqualTo(0);
    }

    [Test]
    public async Task TheColumnModelStillRequiresATenantOnASuppliedSession()
    {
        var (factory, _, connection, transaction) = Column();

        await Assert
            .That(() =>
                factory.WithOptions().Connection(connection).Transaction(transaction).OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("A tenant is required");
    }

    [Test]
    public async Task TheColumnModelBindsTheTenantOfASuppliedSession()
    {
        var (factory, driver, connection, transaction) = Column();

        driver.ReaderFor = _ => Row(Tenant.Value);

        using var session = factory
            .WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .Tenant(Tenant)
            .OpenSession();

        var widget = session.Get<TenantWidget, int>(1);

        await Assert.That(session.TenantIdentifier).IsEqualTo(Tenant);
        await Assert.That(widget).IsNotNull();
        await Assert.That(driver.Events).IsEqualTo("open,begin,execute-in-transaction");
    }

    [Test]
    public async Task TheLastTenantCallWins()
    {
        var (factory, _, connection, transaction) = Column();

        using var session = factory
            .WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .Tenant(Tenant)
            .Tenant(TenantScope.Global)
            .OpenSession();

        await Assert.That(session.TenantIdentifier).IsNull();
    }

    private static (
        SessionFactory Factory,
        ScriptedDriver Driver,
        ScriptedConnection Connection,
        ScriptedTransaction Transaction
    ) Column()
    {
        var driver = new ScriptedDriver();
        var factory = SessionFactory.Create(
            ProviderOver(driver),
            catalog =>
                catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>(),
            TenantIsolation.Column
        );
        var (connection, transaction) = Application(driver);

        return (factory, driver, connection, transaction);
    }

    private static (
        SessionFactory Factory,
        CountingRoutes Routes,
        ScriptedConnection Connection,
        ScriptedTransaction Transaction
    ) Routed()
    {
        var driver = new ScriptedDriver();
        var routes = new CountingRoutes();
        var factory = SessionFactory.Create(
            ProviderOver(driver),
            catalog =>
                catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>(),
            TenantIsolation.Database(routes)
        );
        var (connection, transaction) = Application(new ScriptedDriver());

        return (factory, routes, connection, transaction);
    }

    private static (ScriptedConnection Connection, ScriptedTransaction Transaction) Application(
        ScriptedDriver driver
    )
    {
        var connection = new ScriptedConnection(driver);

        connection.Open();

        return (connection, (ScriptedTransaction)connection.BeginTransaction());
    }

    private static DatabaseProvider ProviderOver(ScriptedDriver driver) =>
        new(PostgreSqlDialect.Instance, new NoopBinder(), new ScriptedDataSource(driver))
        {
            WriteBatching = WriteBatching.None,
        };

    private static DataTableReader Row(Guid tenant)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add(1, tenant, "loaded");

        return table.CreateDataReader();
    }

    private sealed class CountingRoutes : IMultiTenancyConnectionProvider
    {
        public int Resolutions { get; private set; }

        public DatabaseProvider ResolveProvider(TenantIdentifier tenant)
        {
            Resolutions++;

            throw new InvalidOperationException("No route is registered.");
        }
    }
}
