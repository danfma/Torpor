using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// What a row of a native entity query does to an entity the session already tracks (ADR-0023,
/// Amendment 2): nothing (<see cref="EntityRefresh.None"/>), its version only
/// (<see cref="EntityRefresh.Version"/>) or all its state (<see cref="EntityRefresh.Full"/>), over the
/// fake database. The row of an entity nothing tracks is hydrated and tracked in every mode.
/// </summary>
public sealed class NativeSqlRefreshTests
{
    private const string UpdateOrderNotes =
        "UPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NoRefreshReturnsTheTrackedInstanceWithItsInMemoryState(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var loaded = await Load(scenario, session, api, notes: "stored");

        scenario.Database.ReturnsRow(Row(First, "native", version: 4));

        var returned = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.None)
            .UniqueResult(api);

        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(returned!.Notes).IsEqualTo("stored");
        await Assert.That(returned.Version).IsEqualTo(3);
    }

    /// <summary>Only the version moves: the member the application changed stays pending, and the flush checks it against the new version.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionRefreshTakesTheRowsVersionAndKeepsThePendingChange(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var loaded = await Load(scenario, session, api, notes: "stored");

        loaded.Annotate("pending");
        scenario.Database.ReturnsRow(Row(First, "native", version: 4, status: "draft"));

        var returned = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Version)
            .UniqueResult(api);

        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(returned!.Version).IsEqualTo(4);
        await Assert.That(returned.Notes).IsEqualTo("pending");

        await session.Flush(api);

        var update = scenario.Database.Commands[^1];

        await Assert.That(update.Sql).IsEqualTo(UpdateOrderNotes);
        await Assert.That(update.ParameterText).EndsWith($"Int32:5 | Guid:{First} | Int32:4");
    }

    /// <summary>A member the row holds and the instance does not is not taken in a version refresh.</summary>
    [Test]
    public async Task AVersionRefreshLeavesTheOtherMembersAsTheyAre()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var loaded = await Load(scenario, session, SessionApi.Sync, notes: "stored");

        scenario.Database.ReturnsRow(Row(First, "native", version: 4, status: "draft"));

        _ = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Version)
            .UniqueResult();

        await Assert.That(loaded.Notes).IsEqualTo("stored");
        await Assert.That(loaded.Status).IsEqualTo(OrderStatus.Placed);
    }

    /// <summary>NHibernate's <c>Refresh</c>: state, snapshot and version come from the row, and what was pending is gone.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullRefreshTakesTheRowAndDiscardsThePendingChange(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var loaded = await Load(scenario, session, api, notes: "stored");

        loaded.Annotate("pending");
        scenario.Database.ReturnsRow(Row(First, "native", version: 4, status: "draft"));

        var returned = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(returned!.Notes).IsEqualTo("native");
        await Assert.That(returned.Version).IsEqualTo(4);
        await Assert.That(returned.Status).IsEqualTo(OrderStatus.Draft);

        var before = scenario.Database.Commands.Count;

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(before);
    }

    /// <summary>The refresh captured the snapshot again: a change made after it is the only one pending.</summary>
    [Test]
    public async Task AChangeAfterAFullRefreshIsTheOnlyOnePending()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var loaded = await Load(scenario, session, SessionApi.Sync, notes: "stored");

        scenario.Database.ReturnsRow(Row(First, "native", version: 4));

        _ = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult();

        loaded.Annotate("after");
        session.Flush();

        var update = scenario.Database.Commands[^1];

        await Assert.That(update.Sql).IsEqualTo(UpdateOrderNotes);
        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:after | Int32:5 | Guid:{First} | Int32:4");
    }

    [Test]
    [Arguments(EntityRefresh.None, SessionApi.Sync)]
    [Arguments(EntityRefresh.Version, SessionApi.Sync)]
    [Arguments(EntityRefresh.Full, SessionApi.Sync)]
    [Arguments(EntityRefresh.None, SessionApi.Async)]
    [Arguments(EntityRefresh.Version, SessionApi.Async)]
    [Arguments(EntityRefresh.Full, SessionApi.Async)]
    public async Task ARowNothingTracksIsHydratedAndTrackedInEveryMode(
        EntityRefresh refresh,
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(First, "native", version: 4));

        var order = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(refresh)
            .UniqueResult(api);

        await Assert.That(order!.Notes).IsEqualTo("native");
        await Assert.That(order.Version).IsEqualTo(4);

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(First)))
            .IsSameReferenceAs(order);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    /// <summary>A multi-row <c>RETURNING</c>: the tracked row is refreshed in place, the new one is tracked.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AListMixingATrackedAndANewRowRefreshesOneAndTracksTheOther(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var loaded = await Load(scenario, session, api, notes: "stored");

        scenario.Database.ReturnsRows(
            Row(First, "native", version: 4),
            [Values(Second, "inserted", version: 0)]
        );

        var orders = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .List(api);

        await Assert.That(orders).Count().IsEqualTo(2);
        await Assert.That(orders[0]).IsSameReferenceAs(loaded);
        await Assert.That(loaded.Notes).IsEqualTo("native");
        await Assert.That(orders[1]!.Notes).IsEqualTo("inserted");

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Second)))
            .IsSameReferenceAs(orders[1]);
    }

    /// <summary>A new entity, added and not flushed, is not the state its row holds: it is returned as it is.</summary>
    [Test]
    public async Task ANewEntityIsNeverRefreshed()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var added = SessionScenario.NewOrder(First);

        added.Annotate("new");
        session.Add(added);
        scenario.Database.ReturnsRow(Row(First, "native", version: 4));

        var returned = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult();

        await Assert.That(returned).IsSameReferenceAs(added);
        await Assert.That(returned!.Notes).IsEqualTo("new");
        await Assert.That(returned.Version).IsEqualTo(0);
    }

    /// <summary>An entity marked for deletion is refreshed and stays marked: the delete checks the new version.</summary>
    [Test]
    public async Task AnEntityMarkedForDeletionTakesTheRowAndStaysMarked()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var loaded = await Load(scenario, session, SessionApi.Sync, notes: "stored");

        session.Delete(loaded);
        scenario.Database.ReturnsRow(Row(First, "native", version: 4));

        _ = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Version)
            .UniqueResult();

        await Assert.That(loaded.Version).IsEqualTo(4);

        scenario.Database.ReturnsNoRow(["id", "description", "quantity", "order_id"]);
        session.Flush();

        var delete = scenario.Database.Commands[^1];

        await Assert.That(delete.Sql).Contains("DELETE FROM \"orders\"");
        await Assert.That(delete.ParameterText).EndsWith("Int32:4");
    }

    /// <summary>A reference the row holds again forgets the target it had loaded, and takes the row's key.</summary>
    [Test]
    public async Task AFullRefreshOfAReferenceTakesTheRowsKey()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var oldCustomer = Guid.Parse("c0000000-0000-0000-0000-000000000001");
        var newCustomer = Guid.Parse("c0000000-0000-0000-0000-000000000002");

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null, oldCustomer));

        var loaded = session.Get<Order, OrderId>(OrderId.From(First))!;

        await Assert.That(loaded.CustomerId).IsEqualTo(CustomerId.From(oldCustomer));

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null, newCustomer));

        _ = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult();

        await Assert.That(loaded.CustomerId).IsEqualTo(CustomerId.From(newCustomer));
    }

    /// <summary>A reference the row holds as NULL is cleared: the instance had a key, the row has none.</summary>
    [Test]
    public async Task AFullRefreshClearsAReferenceTheRowHoldsAsNull()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var customer = Guid.Parse("c0000000-0000-0000-0000-000000000001");

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null, customer));

        var loaded = session.Get<Order, OrderId>(OrderId.From(First))!;

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null, null));

        _ = session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult();

        await Assert.That(loaded.CustomerId).IsNull();
    }

    /// <summary>A database-generated version (<c>xmin</c>, ADR-0016) is read back too.</summary>
    [Test]
    public async Task AVersionRefreshReadsADatabaseGeneratedVersion()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var id = CustomerId.From(First);

        scenario.Database.ReturnsRow([("id", First), ("name", "Ana"), ("xmin", 7u)]);

        var loaded = session.Get<Customer, CustomerId>(id)!;

        scenario.Database.ReturnsRow([("id", First), ("name", "Bia"), ("xmin", 9u)]);

        _ = session
            .CreateSQLQuery($"SELECT * FROM customers")
            .AddEntity<Customer>(EntityRefresh.Version)
            .UniqueResult();

        await Assert.That(loaded.RowVersion).IsEqualTo(9u);
        await Assert.That(loaded.Name).IsEqualTo("Ana");
    }

    [Test]
    public async Task AVersionRefreshOfAnEntityWithoutAVersionThrowsAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT * FROM labels");

        await Assert
            .That(() => query.AddEntity<Label>(EntityRefresh.Version))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("needs a version column");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);

        // A full refresh of the same entity is fine.
        _ = session.CreateSQLQuery($"SELECT * FROM labels").AddEntity<Label>(EntityRefresh.Full);
    }

    [Test]
    public async Task AnUndefinedRefreshThrowsAndLeavesTheQueryUsable()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT * FROM orders");

        await Assert
            .That(() => query.AddEntity<Order>((EntityRefresh)9))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(() => query.AddEntity<Order>()).ThrowsNothing();
    }

    /// <summary>The statement must return the version like every other mapped column: its absence names the column.</summary>
    [Test]
    public async Task ARowWithoutTheVersionColumnThrowsNamingIt()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([
            .. Row(First, "native", version: 4).Where(column => column.Name != "version"),
        ]);

        await Assert
            .That(() =>
                session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>(EntityRefresh.Version)
                    .UniqueResult()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("version");
    }

    /// <summary><c>UniqueResult</c> over two rows of different entities is non-unique, whatever the refresh.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverTwoReturnedRowsOfDifferentEntitiesIsNonUnique(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(
            Row(First, "one", version: 0),
            [Values(Second, "two", version: 0)]
        );

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>(EntityRefresh.Full)
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();
    }

    /// <summary>
    /// A refresh is applied as each row is read, not when the call ends: a later row that fails
    /// leaves the earlier refresh applied (the database did return that row, so the instance is
    /// right; what a full refresh discards cannot come back). Documented on <see cref="EntityRefresh"/>.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefreshAlreadyAppliedStaysWhenALaterRowOfTheCallFails(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var loaded = await Load(scenario, session, api, notes: "stored");

        loaded.Annotate("pending");
        scenario.Database.ReturnsRows(
            Row(First, "native", version: 4),
            [Values(Second, "two", version: 0)]
        );

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>(EntityRefresh.Full)
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();

        await Assert.That(loaded.Notes).IsEqualTo("native");
        await Assert.That(loaded.Version).IsEqualTo(4);
    }

    /// <summary>
    /// A full refresh is atomic per row: every column is read before any member is written, so a NULL
    /// in a non-nullable column leaves the entity as it was and nothing of the row reaches the next flush.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullRefreshOfARowThatFailsMidRowChangesNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var loaded = await Load(scenario, session, api, notes: "stored");
        var number = loaded.Number;

        // The number comes first and is fine; the status after it is NULL, which Order cannot hold.
        scenario.Database.ReturnsRow([
            .. Row(First, "native", version: 4)
                .Select(column =>
                    column.Name switch
                    {
                        "number" => ("number", (object?)"2026-0099"),
                        "status" => ("status", null),
                        _ => column,
                    }
                ),
        ]);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>(EntityRefresh.Full)
                    .UniqueResult(api)
            )
            .ThrowsException();

        await Assert.That(loaded.Number).IsEqualTo(number);
        await Assert.That(loaded.Notes).IsEqualTo("stored");
        await Assert.That(loaded.Version).IsEqualTo(3);

        // The snapshot is the old one too: only the user's own change is pending.
        loaded.Annotate("mine");
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(UpdateOrderNotes);
    }

    /// <summary>The same refresh inside a user transaction, where new rows are not staged.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefreshInsideAUserTransactionTakesTheRowAsWell(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        var loaded = await Load(scenario, session, api, notes: "stored");

        scenario.Database.ReturnsRows(
            Row(First, "native", version: 4),
            [Values(Second, "inserted", version: 0)]
        );

        var orders = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .List(api);

        await Assert.That(orders[0]).IsSameReferenceAs(loaded);
        await Assert.That(loaded.Notes).IsEqualTo("native");

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Second)))
            .IsSameReferenceAs(orders[1]);

        await transaction.Close(api);
    }

    /// <summary>The row's tenant is verified before anything is written: a foreign row refreshes nothing.</summary>
    [Test]
    public async Task ARowOfAnotherTenantRefreshesNothing()
    {
        var scenario = LedgerScenario.OpenTenant();
        var tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var id = LedgerScenario.LedgerId;

        await using var session = scenario.Factory.OpenSession(
            Torpor.Sessions.MultiTenancy.TenantIdentifier.From(tenant)
        );

        scenario.Database.ReturnsRow([("id", id), ("tenant_id", tenant)]);

        var loaded = session.Get<TenantLedger, Guid>(id)!;

        scenario.Database.ReturnsRow([("id", id), ("tenant_id", foreign)]);

        await Assert
            .That(() =>
                session
                    .CreateSQLQuery($"SELECT * FROM tenant_ledgers")
                    .AddEntity<TenantLedger>(EntityRefresh.Full)
                    .UniqueResult()
            )
            .Throws<TenantMismatchException>();

        await Assert.That(loaded.Tenant).IsEqualTo(tenant);
    }

    private static async Task<Order> Load(
        SessionScenario scenario,
        ISession session,
        SessionApi api,
        string notes
    )
    {
        scenario.Database.ReturnsRow(Row(First, notes, version: 3));

        return (await session.Get<Order, OrderId>(api, OrderId.From(First)))!;
    }

    private static (string Name, object? Value)[] Row(
        Guid id,
        string? notes,
        int version,
        string status = "placed"
    ) =>
        [
            .. OrderRows
                .Columns(id, status, notes, null)
                .Select(column =>
                    column.Name == "version" ? ("version", (object?)version) : column
                ),
        ];

    private static object?[] Values(Guid id, string notes, int version) =>
        [.. Row(id, notes, version).Select(column => column.Value)];
}
