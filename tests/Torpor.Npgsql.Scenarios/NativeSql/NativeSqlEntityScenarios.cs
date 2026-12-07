using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// Native SQL entity results against a real PostgreSQL (ADR-0006, Decisions 6, 8 and 9):
/// <c>AddEntity&lt;T&gt;()</c> hydrates through the column map, reuses the identity map, and stages
/// new entities outside an explicit transaction, so a failed call tracks none of them. An entity
/// is "not tracked" when a later <c>Get</c> sends its select. A suite inherits them with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class NativeSqlEntityScenarios
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    private const string SelectTwo = "SELECT * FROM orders WHERE id IN ($1, $2) ORDER BY id = $3";

    private readonly ScenarioDatabase _database;

    protected NativeSqlEntityScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task QueriedEntitiesAreTrackedAndAChangeIsFlushed(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(first, "placed", null);
        await scenario.Orders.InsertAsync(second, "draft", "notes");

        var orders = await SelectBoth(session, first, second).AddEntity<Order>().List(api);

        await Assert.That(orders.Select(order => order.Id.Value).First()).IsEqualTo(first);
        await Assert.That(orders[1].Status).IsEqualTo(OrderStatus.Draft);
        await Assert.That(orders[1].Total).IsEqualTo(Money.From(99.9m, CurrencyCode.From("BRL")));
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(first)))
            .IsSameReferenceAs(orders[0]);

        orders[0].Annotate("queried, then changed");
        await session.Flush(api);

        await Assert
            .That((await scenario.Orders.FindAsync(first))!.Notes)
            .IsEqualTo("queried, then changed");
        await Assert.That(scenario.Statements).StartsWith($"{SelectTwo}\nUPDATE \"orders\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowOfALoadedEntityReturnsTheLoadedInstanceUnchanged(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "stored");

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

        loaded!.Annotate("changed in memory");

        var queried = await session
            .CreateSQLQuery($"SELECT * FROM orders WHERE id = {id}")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(queried).IsSameReferenceAs(loaded);
        await Assert.That(queried!.Notes).IsEqualTo("changed in memory");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADuplicateRowGivesOneInstanceAndUniqueResultReturnsIt(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", null);

        var orders = await Twice(session, id).AddEntity<Order>().List(api);
        var unique = await Twice(session, id).AddEntity<Order>().UniqueResult(api);

        await Assert.That(orders).Count().IsEqualTo(2);
        await Assert.That(orders[1]).IsSameReferenceAs(orders[0]);
        await Assert.That(unique).IsSameReferenceAs(orders[0]);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverTwoNewRowsThrowsAndTracksNothing(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(first, "placed", null);
        await scenario.Orders.InsertAsync(second, "placed", null);

        await Assert
            .That(async () =>
                await SelectBoth(session, first, second).AddEntity<Order>().UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();

        await AssertNotTracked(scenario, session, api, first);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AConverterErrorOnTheSecondRowTracksNothing(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(first, "placed", null);
        await scenario.Orders.InsertAsync(second, "placed", null);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT id, number, CASE WHEN id = {second} THEN 'bogus' ELSE status END AS status, notes, placed_at, version, total_amount, total_currency, customer_id FROM orders WHERE id IN ({first}, {second}) ORDER BY id = {second}"
                    )
                    .AddEntity<Order>()
                    .List(api)
            )
            .Throws<ArgumentOutOfRangeException>();

        await AssertNotTracked(scenario, session, api, first);
    }

    /// <summary>
    /// An <c>INSERT … RETURNING</c> that fails on its second row, after the auto-flush: the implicit
    /// transaction rolls back, the pending write stays pending, and no returned row is tracked.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailingInsertReturningKeepsTheWritesPendingAndTracksNothing(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (pending, returned) = (Guid.NewGuid(), Guid.NewGuid());

        session.Add(NewOrder(pending));

        var error = await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) VALUES ({returned}, '1', 'placed', NULL, NULL, 0, 1, 'BRL'), ({returned}, '2', 'placed', NULL, NULL, 0, 1, 'BRL') RETURNING *"
                    )
                    .AddEntity<Order>()
                    .List(api)
            )
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert
            .That(scenario.Statements)
            .StartsWith($"BEGIN\n{InsertOrder}\nINSERT INTO orders");
        await Assert.That(scenario.Statements).EndsWith("ROLLBACK");
        await Assert.That(await scenario.Orders.FindAsync(pending)).IsNull();

        session.Add(NewOrder(returned));
        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(pending)).IsNotNull();
        await Assert.That(await scenario.Orders.FindAsync(returned)).IsNotNull();
    }

    /// <summary>
    /// The success path with pending writes: the auto-flush and the query commit together, the
    /// writes are accepted, and the queried entity is tracked, so neither is sent again.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuccessfulQueryCommitsTheAutoFlushAndTracksItsEntities(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (pending, queried) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(queried, "placed", null);
        session.Add(NewOrder(pending));

        var order = await session
            .CreateSQLQuery($"SELECT * FROM orders WHERE id = {queried}")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(queried)))
            .IsSameReferenceAs(order);

        await session.Flush(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nSELECT * FROM orders WHERE id = $1\nCOMMIT");
        await Assert.That(await scenario.Orders.FindAsync(pending)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InsideAnExplicitTransactionRowsJoinTheIdentityMapAsRead(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", null);

        var transaction = await session.Begin(api);
        var order = await session
            .CreateSQLQuery($"SELECT * FROM orders WHERE id = {id}")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(id)))
            .IsSameReferenceAs(order);

        order!.Annotate("in the transaction");
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert
            .That((await scenario.Orders.FindAsync(id))!.Notes)
            .IsEqualTo("in the transaction");
    }

    /// <summary>A missing mapped column throws before the first row, so an empty result is checked too.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissingColumnThrowsEvenForAnEmptyResult(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id, number FROM orders WHERE false")
                    .AddEntity<Order>()
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("status");
    }

    private static ISQLQuery SelectBoth(ISession session, Guid first, Guid second) =>
        session.CreateSQLQuery(
            $"SELECT * FROM orders WHERE id IN ({first}, {second}) ORDER BY id = {second}"
        );

    private static ISQLQuery Twice(ISession session, Guid id) =>
        session.CreateSQLQuery(
            $"SELECT * FROM orders WHERE id = {id} UNION ALL SELECT * FROM orders WHERE id = {id}"
        );

    /// <summary>A later <c>Get</c> of the key misses the identity map, so it sends its select.</summary>
    private static async Task AssertNotTracked(
        NpgsqlScenario scenario,
        ISession session,
        SessionApi api,
        Guid id
    )
    {
        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await Assert.That(loaded).IsNotNull();
        await Assert.That(scenario.Statements).EndsWith(SelectOrder);
    }

    private static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );
}
