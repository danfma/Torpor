using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Tenancy;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Npgsql.Scenarios.Contexts;

/// <summary>
/// The generated session context against PostgreSQL (ADR-0023, slice 1): a walkthrough over a
/// session the factory owns, over a session on the application's connection and transaction
/// (ADR-0018), and over two tenants of a tenant-column mapping (ADR-0013).
/// </summary>
public abstract class ContextScenarios(ScenarioDatabase database)
{
    private static readonly CurrencyCode Currency = CurrencyCode.From("CTX");

    [Test]
    public async Task AContextOverAnOwnedSessionWritesGetsAndQueriesItsAggregates()
    {
        await using var scenario = NpgsqlScenario.Open(database);

        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Context buyer");
        var order = NewOrder();

        order.PlaceFor(customer);

        await using (var session = scenario.Factory.OpenSession())
        {
            var ordering = new OrderingSession(session);

            ordering.Customers.Add(customer);
            ordering.Orders.Add(order);
            await ordering.FlushAsync();
        }

        await using (var session = scenario.Factory.OpenSession())
        {
            var ordering = new OrderingSession(session);
            var loaded = (await ordering.Orders.GetAsync(order.Id, OrderAssociations.Lines))!;
            var ofCustomer = await ordering.Orders.OfCustomer(OrderStatus.Draft, customer.Id);
            var found = await ordering.Orders.FindByNumber(order.Number);
            var same = await ordering.Orders.GetByNumber(order.Number);
            var (drafts, count) = await ReadDraftsAndCountInSnapshotAsync(ordering);

            await Assert.That(loaded.Number).IsEqualTo(order.Number);
            await Assert.That(LazyCollections.IsInitialized(loaded.Lines)).IsTrue();
            await Assert.That(ordering.Orders.Get(order.Id)).IsSameReferenceAs(loaded);
            await Assert.That(ofCustomer.Single()).IsSameReferenceAs(loaded);
            await Assert.That(found).IsSameReferenceAs(loaded);
            await Assert.That(same).IsSameReferenceAs(loaded);
            await Assert.That(drafts).Contains(loaded);
            await Assert.That(count).IsGreaterThanOrEqualTo(drafts.Count);
            await Assert.That(await ordering.Orders.AnyIn(Currency)).IsTrue();
            await Assert.That(await ordering.Orders.AnyIn(CurrencyCode.From("ZZZ"))).IsFalse();
            await Assert.That(await ordering.Orders.FindByNumber(NewOrder().Number)).IsNull();

            await Assert
                .That(async () => await ordering.Orders.GetByNumber(NewOrder().Number))
                .Throws<InvalidOperationException>();

            ordering.Orders.Delete(loaded);
            ordering.Customers.Delete((await ordering.Customers.GetAsync(customer.Id))!);
            await ordering.FlushAsync();
        }

        await Assert.That(await scenario.Orders.FindAsync(order.Id.Value)).IsNull();
    }

    [Test]
    public async Task AContextOverASuppliedSessionFlushesIntoTheApplicationsTransactionAndBeginsNone()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var connection = await database.DataSource.OpenConnectionAsync();

        var rolledBack = NewOrder();
        var committed = NewOrder();

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var session = Supplied(scenario.Factory, connection, transaction);
            var ordering = new OrderingSession(session);

            ordering.Orders.Add(rolledBack);
            await ordering.FlushAsync();

            // The row is in the application's transaction: the context's own query finds it there,
            // and another connection does not see it.
            await Assert
                .That(await ordering.Orders.FindByNumber(rolledBack.Number))
                .IsSameReferenceAs(rolledBack);

            await Assert.That(await scenario.Orders.FindAsync(rolledBack.Id.Value)).IsNull();

            await Assert
                .That(async () => await ordering.BeginTransactionAsync())
                .Throws<InvalidOperationException>();

            await Assert
                .That(() => ordering.BeginTransaction())
                .Throws<InvalidOperationException>();

            await transaction.RollbackAsync();
        }

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var session = Supplied(scenario.Factory, connection, transaction);
            var ordering = new OrderingSession(session);

            ordering.Orders.Add(committed);
            await ordering.FlushAsync();
            await transaction.CommitAsync();
        }

        var written = await scenario.Orders.FindAsync(committed.Id.Value);

        await scenario.Orders.DeleteAsync(committed.Id.Value);

        await Assert.That(await scenario.Orders.FindAsync(rolledBack.Id.Value)).IsNull();
        await Assert.That(written).IsNotNull();
    }

    [Test]
    public async Task AContextOfATenantSessionReadsAndWritesTheRowsOfItsTenantOnly()
    {
        var factory = SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<TenantFolderPersistence, TenantFolder, Guid, TenantFolderSnapshot>();
            catalog.Add<TenantDocumentPersistence, TenantDocument, Guid, TenantDocumentSnapshot>();
        });

        var title = $"context-{Guid.NewGuid():N}";
        var tenants = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var folders = new Dictionary<Guid, Guid>();

        foreach (var tenant in tenants)
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            var library = new TenantLibrary(session);
            var folder = new TenantFolder(Guid.NewGuid(), title);

            library.Folders.Add(folder);
            await library.FlushAsync();

            folders[tenant] = folder.Id;

            await Assert.That(folder.Tenant).IsEqualTo(tenant);
        }

        foreach (var tenant in tenants)
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            var library = new TenantLibrary(session);
            var titled = await library.Folders.Titled(title);
            var foreign = folders[tenants.Single(other => other != tenant)];

            await Assert.That(titled.Single().Id).IsEqualTo(folders[tenant]);
            await Assert.That(titled.Single().Tenant).IsEqualTo(tenant);
            await Assert.That(await library.Folders.CountTitled(title)).IsEqualTo(1L);

            // A query written as text joins its own '||' under the tenant predicate.
            var among = await library.Folders.Among(title, [title]);

            await Assert.That(among.Single().Id).IsEqualTo(folders[tenant]);
            await Assert.That(await library.Folders.GetAsync(foreign)).IsNull();

            library.Folders.Delete(titled.Single());
            await library.FlushAsync();
        }

        await Assert.That(await RowsTitledAsync(title)).IsEqualTo(0L);
    }

    private static Order NewOrder() =>
        new(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From($"CTX-{Guid.NewGuid():N}"),
            Money.From(25m, Currency)
        );

    private static ISession Supplied(
        SessionFactory factory,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    ) => factory.WithOptions().Connection(connection).Transaction(transaction).OpenSession();

    private async Task<long> RowsTitledAsync(string title)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT COUNT(*) FROM tenant_folders WHERE title = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = title });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// Reads drafts and total count in one <c>REPEATABLE READ</c> snapshot so concurrent deletes on
    /// the shared <c>orders</c> table cannot drop rows between the two queries. Commits the
    /// transaction so the session remains open for the rest of the scenario.
    /// </summary>
    private static async Task<(IList<Order> Drafts, long Count)> ReadDraftsAndCountInSnapshotAsync(
        OrderingSession ordering
    )
    {
        await using var snapshot = await ordering.BeginTransactionAsync();

        await ordering
            .Session.CreateSQLQuery($"SET TRANSACTION ISOLATION LEVEL REPEATABLE READ")
            .ExecuteUpdateAsync();

        var drafts = await ordering.Orders.WithStatus(OrderStatus.Draft);
        var count = await ordering.Orders.CountAll();

        await snapshot.CommitAsync();

        return (drafts, count);
    }
}
