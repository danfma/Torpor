using System;
using System.Linq;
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
    public async Task AnIgnoredConflictReturnsNullWithoutAbortingTheTransaction(SessionApi api)
    {
        // Keep InsertIgnoringConflict paired with InsertUnlessPresent: SQL holes become parameters.
        const string InsertIgnoringConflict =
            "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) "
            + "VALUES ($1, '2026-0042', 'placed', $2, NULL, 0, 99.9, 'BRL') ON CONFLICT (id) DO NOTHING RETURNING id";

        static ISQLQuery InsertUnlessPresent(ISession session, Guid id, string notes) =>
            session.CreateSQLQuery(
                $"INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) VALUES ({id}, '2026-0042', 'placed', {notes}, NULL, 0, 99.9, 'BRL') ON CONFLICT (id) DO NOTHING RETURNING id"
            );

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
    public async Task ADeleteOfAnExistingRowReturnsItsId(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "deleted by SQL");

        var deleted = await session
            .CreateSQLQuery($"DELETE FROM orders WHERE id = {id} RETURNING id")
            .UniqueResult<Guid?>(api);

        await Assert.That(deleted).IsEqualTo(id);
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await Assert
            .That(scenario.Statements)
            .IsEqualTo("DELETE FROM orders WHERE id = $1 RETURNING id");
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
        await Assert.That(summary.Channel).IsEqualTo(OrderSummary.DefaultChannel);
        await Assert.That(summary.Lines).IsEqualTo(OrderSummary.UnknownLines);
        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Id).IsEqualTo(summary.Id);
        await Assert.That(stored.Number).IsEqualTo(summary.Number.Value);
        await Assert.That(stored.Status).IsEqualTo("placed");
        await Assert.That(stored.Notes).IsEqualTo(summary.Notes);
        await Assert.That(stored.PlacedAt).IsEqualTo(summary.PlacedAt);
        await Assert.That(stored.TotalAmount).IsEqualTo(summary.TotalAmount);
        await AssertNotTracked(scenario, session, api, id);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"UPDATE orders SET status = 'placed', notes = $1, placed_at = $2, total_amount = $3 WHERE id = $4 RETURNING id, number, status, notes, placed_at, total_amount\n{SelectOrder}"
            );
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

        // Keep InsertReturningEntity paired with the query below: SQL holes become parameters.
        const string InsertReturningEntity =
            "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) "
            + "VALUES ($1, '2026-0042', 'placed', $2, $3, 0, 99.9, 'BRL') RETURNING *";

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
    /// ADR-0006 Decision 8 returns a tracked instance unchanged. Unlike a read of the loaded row,
    /// this native write makes the database diverge from the instance, leaving stale notes in memory;
    /// whether to offer a refresh is an open question. This scenario does not flush the stale entity.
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

    /// <summary>
    /// A native write must bump the version column (or the entity must use xmin) for optimistic
    /// concurrency to see it. This flush matches the unchanged counter but updates only the changed
    /// total, preserving the native-written notes while leaving the tracked notes stale.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushOfAnotherMemberPreservesTheNativeWrittenNotesDespiteTheStaleInstance(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "changed by SQL";
        var total = Money.From(12.5m, CurrencyCode.From("BRL"));

        await scenario.Orders.InsertAsync(id, "draft", "stored");

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

        var returned = await session
            .CreateSQLQuery($"UPDATE orders SET notes = {notes} WHERE id = {id} RETURNING *")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(loaded).IsNotNull();
        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(returned!.Notes).IsEqualTo("stored");

        var afterNativeWrite = await scenario.Orders.FindAsync(id);

        await Assert.That(afterNativeWrite).IsNotNull();
        await Assert.That(afterNativeWrite!.Notes).IsEqualTo(notes);
        await Assert.That(afterNativeWrite.Version).IsEqualTo(0);

        loaded!.Reprice(total);

        await session.Flush(api);

        var stored = await scenario.Orders.FindAsync(id);

        await Assert.That(stored).IsNotNull();
        await Assert.That(stored!.Notes).IsEqualTo(notes);
        await Assert.That(stored.Version).IsEqualTo(1);
        await Assert.That(loaded.Notes).IsEqualTo("stored");
        await Assert.That(stored.TotalAmount).IsEqualTo(total.Amount);
        await Assert.That(stored.TotalCurrency).IsEqualTo(total.Currency.Value);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"{SelectOrder}\nUPDATE orders SET notes = $1 WHERE id = $2 RETURNING *\n"
                    + "UPDATE \"orders\" SET \"total_amount\" = $1, \"total_currency\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5"
            );
    }

    /// <summary>
    /// ADR-0023, Amendment 2: the statement bumps the counter, so the row the refresh takes is the
    /// row the database holds. Without a refresh the instance keeps its in-memory state; a version
    /// refresh syncs its version only; a full refresh takes the whole row.
    /// </summary>
    [Test]
    [Arguments(EntityRefresh.None, SessionApi.Sync)]
    [Arguments(EntityRefresh.None, SessionApi.Async)]
    [Arguments(EntityRefresh.Version, SessionApi.Sync)]
    [Arguments(EntityRefresh.Version, SessionApi.Async)]
    [Arguments(EntityRefresh.Full, SessionApi.Sync)]
    [Arguments(EntityRefresh.Full, SessionApi.Async)]
    public async Task AnUpdateOfATrackedEntityRefreshesItAsTheModeSays(
        EntityRefresh refresh,
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "stored");

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

        var returned = await session
            .CreateSQLQuery(
                $"UPDATE orders SET notes = 'changed by SQL', version = version + 1 WHERE id = {id} RETURNING *"
            )
            .AddEntity<Order>(refresh)
            .UniqueResult(api);

        await Assert.That(returned).IsSameReferenceAs(loaded);

        await Assert
            .That(returned!.Notes)
            .IsEqualTo(refresh == EntityRefresh.Full ? "changed by SQL" : "stored");

        await Assert.That(returned.Version).IsEqualTo(refresh == EntityRefresh.None ? 0 : 1);
    }

    /// <summary>
    /// A native write and an in-memory change of the same column, then a flush (no automatic flush
    /// in between): without a refresh the instance's version is stale, so the flush matches the
    /// unchanged counter and silently overwrites the native write; a full refresh discards the
    /// pending change, so the native write survives; a version refresh keeps the pending change
    /// pending against the new version, so it is written on purpose, on top of the native write.
    /// </summary>
    [Test]
    [Arguments(EntityRefresh.None, SessionApi.Sync, "memory", 1)]
    [Arguments(EntityRefresh.None, SessionApi.Async, "memory", 1)]
    [Arguments(EntityRefresh.Version, SessionApi.Sync, "memory", 1)]
    [Arguments(EntityRefresh.Version, SessionApi.Async, "memory", 1)]
    [Arguments(EntityRefresh.Full, SessionApi.Sync, "native", 0)]
    [Arguments(EntityRefresh.Full, SessionApi.Async, "native", 0)]
    public async Task ANativeWriteAndAnInMemoryChangeOfTheSameColumnThenAFlush(
        EntityRefresh refresh,
        SessionApi api,
        string stored,
        int version
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "initial");

        session.FlushMode = FlushMode.Manual;

        var loaded = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;

        loaded.Annotate("memory");

        // The native write does not bump the counter, as a hand-written statement may forget to.
        _ = await session
            .CreateSQLQuery($"UPDATE orders SET notes = 'native' WHERE id = {id} RETURNING *")
            .AddEntity<Order>(refresh)
            .UniqueResult(api);

        await session.Flush(api);

        var row = await scenario.Orders.FindAsync(id);

        await Assert.That(row!.Notes).IsEqualTo(stored);
        await Assert.That(row.Version).IsEqualTo(version);
        await Assert.That(loaded.Notes).IsEqualTo(stored);
    }

    /// <summary>A multi-row <c>RETURNING</c> mixing a tracked row and a new one: the first is refreshed in place, the second is tracked.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMultiRowReturningRefreshesTheTrackedRowAndTracksTheNewOne(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var tracked = Guid.NewGuid();
        var other = Guid.NewGuid();

        await scenario.Orders.InsertAsync(tracked, "placed", "stored");
        await scenario.Orders.InsertAsync(other, "placed", "other");

        var loaded = (await session.Get<Order, OrderId>(api, OrderId.From(tracked)))!;

        var orders = await session
            .CreateSQLQuery(
                $"UPDATE orders SET notes = 'bulk' WHERE id IN ({tracked}, {other}) RETURNING * "
            )
            .AddEntity<Order>(EntityRefresh.Full)
            .List(api);

        await Assert.That(orders).Count().IsEqualTo(2);

        await Assert
            .That(string.Join(",", orders.Select(order => order.Notes)))
            .IsEqualTo("bulk,bulk");

        await Assert.That(orders.Contains(loaded)).IsTrue();

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(other)))
            .IsSameReferenceAs(orders.Single(order => order != loaded));
    }

    /// <summary><c>UniqueResult</c> over two returned rows is non-unique; the write itself already ran.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverTwoReturnedRowsIsNonUnique(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await scenario.Orders.InsertAsync(first, "placed", "one");
        await scenario.Orders.InsertAsync(second, "placed", "two");

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"UPDATE orders SET notes = 'bulk' WHERE id IN ({first}, {second}) RETURNING *"
                    )
                    .AddEntity<Order>()
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();

        await Assert.That((await scenario.Orders.FindAsync(first))!.Notes).IsEqualTo("bulk");
        await Assert.That((await scenario.Orders.FindAsync(second))!.Notes).IsEqualTo("bulk");
    }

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
