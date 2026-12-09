using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.NativeSql.Projections;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// Native SQL writes returning scalars, DTOs and entities against PostgreSQL, under JIT and Native AOT.
/// </summary>
public abstract class NativeSqlReturningScenarios
{
    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    private const string InsertIgnoringConflict =
        "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) "
        + "VALUES ($1, '2026-0042', 'placed', $2, NULL, 0, 99.9, 'BRL') ON CONFLICT (id) DO NOTHING RETURNING id";

    private const string InsertReturningEntity =
        "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) "
        + "VALUES ($1, '2026-0042', 'placed', $2, $3, 0, 99.9, 'BRL') RETURNING *";

    private readonly ScenarioDatabase _database;

    protected NativeSqlReturningScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateReturnsTheVersionAndPersistsTheNewNotes(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "changed by SQL";

        await scenario.Orders.InsertAsync(id, "placed", "stored");

        var version = await session
            .CreateSQLQuery($"UPDATE orders SET notes = {notes} WHERE id = {id} RETURNING version")
            .UniqueResult<int?>(api);

        var stored = await scenario.Orders.FindAsync(id);

        await Assert.That(version).IsEqualTo(0);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Version).IsEqualTo(version!.Value);
        await Assert.That(stored.Notes).IsEqualTo(notes);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo("UPDATE orders SET notes = $1 WHERE id = $2 RETURNING version");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AConflictingInsertReturnsNullAndLeavesTheTransactionCommittable(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "first insert";
        var transaction = await session.Begin(api);

        var inserted = await InsertUnlessPresent(session, id, notes).UniqueResult<Guid?>(api);

        var conflicting = await InsertUnlessPresent(session, id, "second insert")
            .UniqueResult<Guid?>(api);

        var count = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = {id}")
            .UniqueResult<long>(api);

        await transaction.Commit(api);
        await transaction.Close(api);

        var stored = await scenario.Orders.FindAsync(id);

        await Assert.That(inserted).IsEqualTo(id);
        await Assert.That(conflicting).IsNull();
        await Assert.That(count).IsEqualTo(1L);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id).IsEqualTo(id);
        await Assert.That(stored.Number).IsEqualTo("2026-0042");
        await Assert.That(stored.Status).IsEqualTo("placed");
        await Assert.That(stored.Notes).IsEqualTo(notes);
        await Assert.That(stored.PlacedAt).IsNull();
        await Assert.That(stored.Version).IsEqualTo(0);
        await Assert.That(stored.TotalAmount).IsEqualTo(99.9m);
        await Assert.That(stored.TotalCurrency).IsEqualTo("BRL");

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"BEGIN\n{InsertIgnoringConflict}\n{InsertIgnoringConflict}\nSELECT count(*) FROM orders WHERE id = $1\nCOMMIT"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteMatchingNoRowReturnsNullAndAnEmptyList(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var missing = Guid.NewGuid();
        var existing = Guid.NewGuid();

        await scenario.Orders.InsertAsync(existing, "placed", "kept");

        var unique = await session
            .CreateSQLQuery($"DELETE FROM orders WHERE id = {missing} RETURNING id")
            .UniqueResult<Guid?>(api);

        var list = await session
            .CreateSQLQuery($"DELETE FROM orders WHERE id = {missing} RETURNING id")
            .List<Guid?>(api);

        await Assert.That(unique).IsNull();
        await Assert.That(list).Count().IsEqualTo(0);
        await Assert.That(await scenario.Orders.FindAsync(missing)).IsNull();

        await Assert.That((await scenario.Orders.FindAsync(existing))!.Notes).IsEqualTo("kept");

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                "DELETE FROM orders WHERE id = $1 RETURNING id\nDELETE FROM orders WHERE id = $1 RETURNING id"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateReturnsANewDtoAndTracksNoEntity(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "projected update";
        var placedAt = new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);

        await scenario.Orders.InsertAsync(id, "draft", "stored");

        var summary = await session
            .CreateSQLQuery(
                $"UPDATE orders SET status = 'placed', notes = {notes}, placed_at = {placedAt}, total_amount = {12.5m} WHERE id = {id} RETURNING id, number, status, notes, placed_at, total_amount"
            )
            .SetResultTransformer(Transformers.AliasToBean<OrderSummary>())
            .UniqueResult(api);

        var stored = await scenario.Orders.FindAsync(id);

        await Assert.That(summary).IsNotNull();
        await Assert.That(summary!.Id).IsEqualTo(id);
        await Assert.That(summary.Number).IsEqualTo(OrderNumber.From("2026-0042"));
        await Assert.That(summary.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(summary.Notes).IsEqualTo(notes);
        await Assert.That(summary.PlacedAt).IsEqualTo(placedAt);
        await Assert.That(summary.TotalAmount).IsEqualTo(12.5m);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id).IsEqualTo(summary.Id);
        await Assert.That(stored.Number).IsEqualTo(summary.Number.Value);
        await Assert.That(stored.Status).IsEqualTo("placed");
        await Assert.That(stored.Notes).IsEqualTo(summary.Notes);
        await Assert.That(stored.PlacedAt).IsEqualTo(summary.PlacedAt);
        await Assert.That(stored.TotalAmount).IsEqualTo(summary.TotalAmount);
        await AssertNotTracked(scenario, session, api, id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertReturnsANewTrackedEntityWithoutALaterSelect(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "inserted by SQL";
        var placedAt = new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);

        var order = await session
            .CreateSQLQuery(
                $"INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) VALUES ({id}, '2026-0042', 'placed', {notes}, {placedAt}, 0, 99.9, 'BRL') RETURNING *"
            )
            .AddEntity<Order>()
            .UniqueResult(api);

        var stored = await scenario.Orders.FindAsync(id);

        await Assert.That(order).IsNotNull();
        await Assert.That(order!.Id).IsEqualTo(OrderId.From(id));
        await Assert.That(order.Number).IsEqualTo(OrderNumber.From("2026-0042"));
        await Assert.That(order.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(order.Notes).IsEqualTo(notes);
        await Assert.That(order.PlacedAt).IsEqualTo(placedAt);
        await Assert.That(order.Total).IsEqualTo(Money.From(99.9m, CurrencyCode.From("BRL")));
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id).IsEqualTo(id);
        await Assert.That(stored.Number).IsEqualTo("2026-0042");
        await Assert.That(stored.Status).IsEqualTo("placed");
        await Assert.That(stored.Notes).IsEqualTo(notes);
        await Assert.That(stored.PlacedAt).IsEqualTo(placedAt);
        await Assert.That(stored.Version).IsEqualTo(0);
        await Assert.That(stored.TotalAmount).IsEqualTo(99.9m);
        await Assert.That(stored.TotalCurrency).IsEqualTo("BRL");

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(id)))
            .IsSameReferenceAs(order);

        await Assert.That(scenario.Statements).IsEqualTo(InsertReturningEntity);
    }

    /// <summary>
    /// The current rule (ADR-0009 Decision 3) returns a tracked instance unchanged, so a native
    /// write-and-return leaves stale notes in memory. ADR-0023 slice 2 will decide whether to offer
    /// a refresh; this scenario does not flush the stale entity.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateReturnsTheTrackedEntityUnchangedWhileTheDatabaseHasNewNotes(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "changed by SQL";

        await scenario.Orders.InsertAsync(id, "placed", "stored");

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

        var returned = await session
            .CreateSQLQuery($"UPDATE orders SET notes = {notes} WHERE id = {id} RETURNING *")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(loaded).IsNotNull();
        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(returned!.Notes).IsEqualTo("stored");

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo(notes);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"{SelectOrder}\nUPDATE orders SET notes = $1 WHERE id = $2 RETURNING *");
    }

    private static ISQLQuery InsertUnlessPresent(ISession session, Guid id, string notes) =>
        session.CreateSQLQuery(
            $"INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) VALUES ({id}, '2026-0042', 'placed', {notes}, NULL, 0, 99.9, 'BRL') ON CONFLICT (id) DO NOTHING RETURNING id"
        );

    /// <summary>A later Get sends its select because the projection did not track an entity.</summary>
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
}
