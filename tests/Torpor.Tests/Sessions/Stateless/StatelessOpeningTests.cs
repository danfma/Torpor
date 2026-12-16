using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Opening a stateless session (ADR-0033, Decision 1): the factory's three overloads and the
/// builder follow <c>OpenSession</c>'s rules and ADR-0018's validation order, and send nothing.
/// </summary>
public sealed class StatelessOpeningTests
{
    private static readonly TenantIdentifier Tenant = TenantIdentifier.From(StatelessWorld.Tenant);

    [Test]
    public async Task OpeningWithoutATenantSendsNothingAndOpensItsConnectionOnFirstUse()
    {
        var world = new StatelessWorld();

        await using var session = world.Factory.OpenStatelessSession();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(session.TenantIdentifier).IsNull();
        await Assert.That(world.Driver.ConnectionsCreated).IsEqualTo(0);
        await Assert.That(world.Driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task OpeningForATenantKeepsItAndSendsNothing()
    {
        var world = new StatelessWorld(tenanted: true);

        await using var session = world.Factory.OpenStatelessSession(Tenant);

        await Assert.That(session.TenantIdentifier).IsEqualTo(Tenant);
        await Assert.That(world.Driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task OpeningTheGlobalScopeHasNoTenant()
    {
        var world = new StatelessWorld(tenanted: true);

        await using var session = world.Factory.OpenStatelessSession(TenantScope.Global);

        await Assert.That(session.TenantIdentifier).IsNull();
        await Assert
            .That(() => world.Factory.OpenStatelessSession((TenantScope)null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AFactoryThatRequiresATenantRefusesAnOpeningWithoutOne()
    {
        var world = new StatelessWorld(tenanted: true);

        await Assert
            .That(() => world.Factory.OpenStatelessSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("A tenant is required");
        await Assert
            .That(() => world.Factory.OpenStatelessSession(default(TenantIdentifier)))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task AFactoryWithoutIsolationRefusesATenant()
    {
        var world = new StatelessWorld();

        await Assert
            .That(() => world.Factory.OpenStatelessSession(Tenant))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ABuilderOpensAStatelessSessionWithTheTenantItHolds()
    {
        var world = new StatelessWorld(tenanted: true);

        await using var tenant = world.Factory.WithOptions().Tenant(Tenant).OpenStatelessSession();
        await using var global = world
            .Factory.WithOptions()
            .Tenant(Tenant)
            .Tenant(TenantScope.Global)
            .OpenStatelessSession();

        await Assert.That(tenant.TenantIdentifier).IsEqualTo(Tenant);
        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(world.Driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task ABuilderChecksBothOrNeitherFirst()
    {
        var world = new StatelessWorld(tenanted: true);
        var (connection, transaction) = Application(world.Driver);

        await Assert
            .That(() => world.Factory.WithOptions().Connection(connection).OpenStatelessSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Supply both the connection and its transaction");
        await Assert
            .That(() => world.Factory.WithOptions().Transaction(transaction).OpenStatelessSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Supply both the connection and its transaction");
    }

    [Test]
    public async Task ABuilderRefusesRoutingBeforeItResolvesAnyRoute()
    {
        var routes = new CountingRoutes();
        var driver = new ScriptedDriver();
        var factory = SessionFactory.Create(
            ProviderOver(driver),
            catalog => catalog.Add<DepotPersistence, Depot, int, DepotSnapshot>(),
            TenantIsolation.Database(routes)
        );
        var (connection, transaction) = Application(new ScriptedDriver());

        await Assert
            .That(() =>
                factory
                    .WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .Tenant(Tenant)
                    .OpenStatelessSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "cannot use a supplied connection with TenantIsolation.Database"
            );

        await Assert.That(routes.Resolutions).IsEqualTo(0);
    }

    [Test]
    public async Task ABuilderChecksTheTenantBeforeTheConnection()
    {
        var world = new StatelessWorld(tenanted: true);
        var (connection, transaction) = Application(world.Driver);

        connection.Close();

        await Assert
            .That(() =>
                world
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .OpenStatelessSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("A tenant is required");
    }

    [Test]
    [Arguments(ConnectionState.Open)]
    [Arguments(ConnectionState.Closed)]
    public async Task ABuilderChecksTheDriverTypeBeforeWhetherTheConnectionIsOpen(
        ConnectionState state
    )
    {
        var world = new StatelessWorld();
        var (_, transaction) = Application(world.Driver);

        await Assert
            .That(() =>
                world
                    .Factory.WithOptions()
                    .Connection(new ForeignConnection(state))
                    .Transaction(transaction)
                    .OpenStatelessSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is not a connection of the factory's provider");
    }

    [Test]
    public async Task ABuilderRefusesAClosedConnectionAndNeverOpensIt()
    {
        var world = new StatelessWorld();
        var (connection, transaction) = Application(world.Driver);

        connection.Close();

        var events = world.Driver.Events;

        await Assert
            .That(() =>
                world
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .OpenStatelessSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("The supplied connection must be open");

        await Assert.That(world.Driver.Events).IsEqualTo(events);
    }

    [Test]
    public async Task ABuilderRefusesATransactionOfAnotherConnection()
    {
        var world = new StatelessWorld();
        var (connection, _) = Application(world.Driver);
        var (_, foreign) = Application(world.Driver);

        await Assert
            .That(() =>
                world
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(foreign)
                    .OpenStatelessSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not belong to the supplied connection");
    }

    [Test]
    public async Task ASuppliedSessionOpensNothingAndRunsInTheApplicationsTransaction()
    {
        var world = new StatelessWorld();
        var (connection, transaction) = Application(world.Driver);
        var events = world.Driver.Events;

        await using (
            var session = world
                .Factory.WithOptions()
                .Connection(connection)
                .Transaction(transaction)
                .OpenStatelessSession()
        )
        {
            await Assert.That(world.Driver.Events).IsEqualTo(events);

            session.Insert(new Marker(1));
        }

        await Assert.That(world.Driver.Events).IsEqualTo($"{events},execute-in-transaction");
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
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

    /// <summary>A connection of a driver other than the factory's.</summary>
    private sealed class ForeignConnection(ConnectionState state) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = "foreign";

        public override string Database => "foreign";

        public override string DataSource => "foreign";

        public override string ServerVersion => "0";

        public override ConnectionState State => state;

        public override void ChangeDatabase(string databaseName) { }

        public override void Close() { }

        public override void Open() { }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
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
