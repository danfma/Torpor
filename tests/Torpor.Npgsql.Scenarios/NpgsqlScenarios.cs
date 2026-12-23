using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Binding;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Hydration;
using Torpor.Npgsql.Scenarios.Parcels;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios;

/// <summary>
/// The walking-skeleton scenarios against a real PostgreSQL, through the generated persistences and
/// the Npgsql adapter. A suite inherits them with <c>[InheritsTests]</c> and supplies the database.
/// Every scenario uses identifiers of its own, so scenarios run in parallel and on a reused database.
/// </summary>
public abstract partial class NpgsqlScenarios
{
    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    // Deleting a loaded order loads its lines first, because the mapping cascades the delete (ADR-0009).
    private const string SelectOrderLines =
        "SELECT \"id\", \"description\", \"quantity\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = $1";

    // Several tracked orders at once: the lines edge has BatchSize(25) (ADR-0017).
    private const string SelectOrderLinesOfOrders =
        "SELECT \"id\", \"description\", \"quantity\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = ANY($1)";

    private const string DeleteOrder =
        "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"version\" = $2";

    private const string UpdateNotes =
        "UPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    /// <summary>
    /// The constraint key of every scenario that creates a login role: granting it access updates
    /// the tables' catalog rows, which concurrent grants would update at the same time.
    /// </summary>
    private const string LoginRoles = "login-roles";

    private const string SelectParcel =
        "SELECT \"id\", \"order_id\" FROM \"parcels\" WHERE \"id\" = $1";

    private const string UpdateTopicTitle =
        "UPDATE \"topics\" SET \"title\" = $1 WHERE \"code\" = $2";

    private const string SelectTopic =
        "SELECT \"code\", \"title\" FROM \"topics\" WHERE \"code\" = $1";

    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 30, 15, TimeSpan.Zero);

    private readonly ScenarioDatabase _database;

    protected NpgsqlScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddThenFlushInsertsTheRowOnce(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));
        await session.Flush(api);
        await session.Flush(api);

        await Assert.That(scenario.Statements).IsEqualTo(InsertOrder);

        await Assert
            .That(await scenario.Orders.FindAsync(id))
            .IsEqualTo(new OrderRow(id, "2026-0042", "draft", null, null, 0, 99.9m, "BRL"));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetLoadsTheRowOnceAndThenHitsTheIdentityMap(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "fragile");

        await using var session = scenario.Factory.OpenSession();

        var first = await session.Get<Order, OrderId>(api, OrderId.From(id));
        var second = await session.Get<Order, OrderId>(api, OrderId.From(id));
        var missing = await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid()));

        await Assert.That(first).IsNotNull();
        await Assert.That(first!.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(first.Notes).IsEqualTo("fragile");
        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(missing).IsNull();

        // One SELECT for the first Get, none for the hit, one for the missing row.
        await Assert.That(scenario.Statements).IsEqualTo($"{SelectOrder}\n{SelectOrder}");
    }

    /// <summary>
    /// ADR-0006, Decision 8: under a case-insensitive collation the row of <c>Get(upper)</c> has the
    /// key <c>lower</c>, already tracked, so the tracked instance comes back and nothing is
    /// hydrated over it.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetByAKeyEqualUnderTheCollationReturnsTheTrackedInstance(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var code = TopicCode();

        await scenario.Topics.InsertAsync(code, "About");

        await using var session = scenario.Factory.OpenSession();

        var tracked = await session.Get<Topic, string>(api, code);

        await scenario.Topics.SetTitleAsync(code, "Changed on the server");

        var found = await session.Get<Topic, string>(api, code.ToUpperInvariant());

        await Assert.That(found).IsSameReferenceAs(tracked);
        await Assert.That(found!.Title).IsEqualTo("About");
        await Assert.That(scenario.Statements).IsEqualTo($"{SelectTopic}\n{SelectTopic}");

        await Assert
            .That(string.Join(" | ", scenario.Binder.Parameters.Select(Describe)))
            .IsEqualTo($"String:{code} | String:{code.ToUpperInvariant()}");
    }

    /// <summary>
    /// The tracked instance keeps its unflushed change across a second non-canonical <c>Get</c>, and
    /// the flush updates the row by its canonical key.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChangeToAnEntityGotByANonCanonicalKeyIsFlushedByItsCanonicalKey(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var code = TopicCode();
        var upper = code.ToUpperInvariant();

        await scenario.Topics.InsertAsync(code, "About");

        await using var session = scenario.Factory.OpenSession();

        var topic = await session.Get<Topic, string>(api, upper);

        topic!.Retitle("Renamed");

        var again = await session.Get<Topic, string>(api, upper);

        await session.Flush(api);

        await Assert.That(again).IsSameReferenceAs(topic);
        await Assert.That(again!.Title).IsEqualTo("Renamed");
        await Assert.That(await scenario.Topics.FindTitleAsync(code)).IsEqualTo("Renamed");

        // Each non-canonical Get queries again; the UPDATE binds the canonical key.
        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"{SelectTopic}\n{SelectTopic}\n{UpdateTopicTitle}");

        await Assert
            .That(string.Join(" | ", scenario.Binder.Parameters.Select(Describe)))
            .IsEqualTo($"String:{upper} | String:{upper} | String:Renamed | String:{code}");
    }

    /// <summary>
    /// Generated <c>ReadId</c> and <c>Hydrate</c> over a resolved <c>ColumnMap</c>, against the real
    /// reader: the result's columns arrive in reverse order, with a NULL in a nullable column, and
    /// a reference-type key.
    /// </summary>
    [Test]
    [NotInParallel(new[] { nameof(CountingOrderIdConverter), ParcelTable.LockKey })]
    public async Task GeneratedHydrationReadsColumnsInAnotherOrderThroughAColumnMap()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var assigned = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var unassigned = Guid.NewGuid();
        var code = TopicCode();

        await scenario.Parcels.InsertAsync(assigned, orderId);
        await scenario.Parcels.InsertAsync(unassigned, null);
        await scenario.Topics.InsertAsync(code, "About");

        // Shape (id, order_id) and (code, title); the queries select them the other way round.
        var reversed = ResolvedColumns.Map([1, 0]);

        var withOrder = await ReadReversedAsync(
            "SELECT order_id, id FROM parcels WHERE id = $1",
            assigned,
            reader =>
                ResolvedColumns.Read<ParcelPersistence, Parcel, Guid, ParcelSnapshot>(
                    reader,
                    reversed
                )
        );

        var withoutOrder = await ReadReversedAsync(
            "SELECT order_id, id FROM parcels WHERE id = $1",
            unassigned,
            reader =>
                ResolvedColumns.Read<ParcelPersistence, Parcel, Guid, ParcelSnapshot>(
                    reader,
                    reversed
                )
        );

        var topic = await ReadReversedAsync(
            "SELECT title, code FROM topics WHERE code = $1",
            code,
            reader =>
                ResolvedColumns.Read<TopicPersistence, Topic, string, TopicSnapshot>(
                    reader,
                    reversed
                )
        );

        await Assert.That(withOrder.Id).IsEqualTo(assigned);
        await Assert.That(withOrder.OrderId).IsEqualTo(OrderId.From(orderId));
        await Assert.That(withoutOrder.Id).IsEqualTo(unassigned);
        await Assert.That(withoutOrder.OrderId).IsNull();
        await Assert.That(topic.Code).IsEqualTo(code);
        await Assert.That(topic.Title).IsEqualTo("About");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetByAKeyEqualUnderTheCollationTracksTheRowUnderItsOwnKey(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var code = TopicCode();

        await scenario.Topics.InsertAsync(code, "About");

        await using var session = scenario.Factory.OpenSession();

        var loaded = await session.Get<Topic, string>(api, code.ToUpperInvariant());
        var hit = await session.Get<Topic, string>(api, code);

        await Assert.That(loaded!.Code).IsEqualTo(code);
        await Assert.That(hit).IsSameReferenceAs(loaded);
        await Assert.That(scenario.Statements).IsEqualTo(SelectTopic);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FlushOfACleanEntityIssuesNoUpdate(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();

        _ = await session.Get<Order, OrderId>(api, OrderId.From(id));
        await session.Flush(api);

        await Assert.That(scenario.Statements).IsEqualTo(SelectOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ChangingOneFieldUpdatesOnlyThatColumn(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        // Another writer changes a column this session does not touch.
        await scenario.Orders.SetTotalAmountAsync(id, 5m);

        order!.Annotate("keep upright");
        await session.Flush(api);
        await session.Flush(api);

        // A full-row UPDATE would have written the stale total back over the other writer's change.
        await Assert
            .That(await scenario.Orders.FindAsync(id))
            .IsEqualTo(new OrderRow(id, "2026-0042", "draft", "keep upright", null, 1, 5m, "BRL"));

        await Assert.That(scenario.Statements).IsEqualTo($"{SelectOrder}\n{UpdateNotes}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushOfOneEntitySendsNoTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        order!.Annotate("keep upright");
        await session.Flush(api);

        await Assert.That(scenario.Statements).IsEqualTo($"{SelectOrder}\n{UpdateNotes}");

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("keep upright");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushOfTwoEntitiesSendsThemInOneBatchWithNoTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        session.Add(NewOrder(first));
        session.Add(NewOrder(second));
        await session.Flush(api);
        await session.Flush(api);

        // One round trip: the batch is atomic on its own (see the premise scenario below).
        await Assert.That(scenario.Statements).IsEqualTo($"BATCH {InsertOrder}; {InsertOrder}");
        await Assert.That(await scenario.Orders.FindAsync(first)).IsNotNull();
        await Assert.That(await scenario.Orders.FindAsync(second)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchThatIsNotDeclaredAtomicRunsInATransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database, WriteBatching.InTransaction);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        session.Add(NewOrder(first));
        session.Add(NewOrder(second));
        await session.Flush(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\nBATCH {InsertOrder}; {InsertOrder}\nCOMMIT");

        await Assert.That(await scenario.Orders.FindAsync(first)).IsNotNull();
        await Assert.That(await scenario.Orders.FindAsync(second)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WithoutBatchingAFlushSendsOneCommandPerWriteInATransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database, WriteBatching.None);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        session.Add(NewOrder(first));
        session.Add(NewOrder(second));
        await session.Flush(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\n{InsertOrder}\nCOMMIT");

        await Assert.That(await scenario.Orders.FindAsync(first)).IsNotNull();
        await Assert.That(await scenario.Orders.FindAsync(second)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchWhoseSecondStatementFailsAppliesNothingAndKeepsEveryWritePending(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var first = Guid.NewGuid();
        var duplicate = Guid.NewGuid();
        var third = Guid.NewGuid();

        await scenario.Orders.InsertAsync(duplicate, "placed", "fragile");

        await using var session = scenario.Factory.OpenSession();

        session.Add(NewOrder(first));
        session.Add(NewOrder(duplicate));
        session.Add(NewOrder(third));

        var error = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        // The server rejected the second INSERT, so the implicit transaction of the batch rolled
        // the first one back and skipped the third: nothing applied, and the session stays usable.
        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(await scenario.Orders.FindAsync(first)).IsNull();
        await Assert.That(await scenario.Orders.FindAsync(third)).IsNull();

        await scenario.Orders.DeleteAsync(duplicate);
        await session.Flush(api);

        // Every write was still pending, so the retry writes each of them once.
        var batch = $"BATCH {InsertOrder}; {InsertOrder}; {InsertOrder}";

        await Assert.That(scenario.Statements).IsEqualTo($"{batch}\n{batch}");
        await Assert.That(await scenario.Orders.FindAsync(first)).IsNotNull();
        await Assert.That((await scenario.Orders.FindAsync(duplicate))!.Status).IsEqualTo("draft");
        await Assert.That(await scenario.Orders.FindAsync(third)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ValueObjectsRoundTrip(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        var order = new Order(
            OrderId.From(id),
            OrderNumber.From("2026-0777"),
            Money.From(1234.56m, CurrencyCode.From("USD"))
        );

        order.Place(PlacedAt);
        order.Annotate("gift");

        await using (var writer = scenario.Factory.OpenSession())
        {
            writer.Add(order);
            await writer.Flush(api);
        }

        await using var reader = scenario.Factory.OpenSession();

        var loaded = await reader.Get<Order, OrderId>(api, OrderId.From(id));

        await Assert.That(loaded).IsNotNull();
        await Assert.That(loaded).IsNotSameReferenceAs(order);
        await Assert.That(loaded!.Id).IsEqualTo(order.Id);
        await Assert.That(loaded.Number).IsEqualTo(order.Number);
        await Assert.That(loaded.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(loaded.Total).IsEqualTo(order.Total);
        await Assert.That(loaded.Notes).IsEqualTo("gift");
        await Assert.That(loaded.PlacedAt).IsEqualTo(PlacedAt);

        await Assert
            .That(await scenario.Orders.FindAsync(id))
            .IsEqualTo(
                new OrderRow(id, "2026-0777", "placed", "gift", PlacedAt, 0, 1234.56m, "USD")
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    [NotInParallel(new[] { nameof(CountingOrderIdConverter), ParcelTable.LockKey })]
    public async Task NullsRoundTripWithoutReachingTheConverter(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var orderId = Guid.NewGuid();
        var unassignedId = Guid.NewGuid();
        var toProviderCalls = CountingOrderIdConverter.ToProviderCalls;
        var fromProviderCalls = CountingOrderIdConverter.FromProviderCalls;

        await using (var writer = scenario.Factory.OpenSession())
        {
            writer.Add(NewOrder(orderId));
            writer.Add(new Parcel(unassignedId, null));
            await writer.Flush(api);
        }

        await using (var reader = scenario.Factory.OpenSession())
        {
            var order = await reader.Get<Order, OrderId>(api, OrderId.From(orderId));
            var parcel = await reader.Get<Parcel, Guid>(api, unassignedId);

            await Assert.That(order!.Notes).IsNull();
            await Assert.That(order.PlacedAt).IsNull();
            await Assert.That(parcel!.OrderId).IsNull();
        }

        await Assert.That(CountingOrderIdConverter.ToProviderCalls).IsEqualTo(toProviderCalls);
        await Assert.That(CountingOrderIdConverter.FromProviderCalls).IsEqualTo(fromProviderCalls);

        // The same paths with a value do reach the converter, so the counts above are not vacuous.
        var assignedId = Guid.NewGuid();

        await using (var writer = scenario.Factory.OpenSession())
        {
            writer.Add(new Parcel(assignedId, OrderId.From(orderId)));
            await writer.Flush(api);
        }

        await using (var reader = scenario.Factory.OpenSession())
        {
            var parcel = await reader.Get<Parcel, Guid>(api, assignedId);

            await Assert.That(parcel!.OrderId).IsEqualTo(OrderId.From(orderId));
        }

        await Assert.That(CountingOrderIdConverter.ToProviderCalls).IsEqualTo(toProviderCalls + 1);

        await Assert
            .That(CountingOrderIdConverter.FromProviderCalls)
            .IsEqualTo(fromProviderCalls + 1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RollbackUndoesTheFlushedWritesAndDiscardsTheSession(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var transaction = await session.Begin(api);

        session.Add(NewOrder(id));
        await session.Flush(api);
        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert.That(scenario.Statements).IsEqualTo($"BEGIN\n{InsertOrder}\nROLLBACK");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CommitFlushesPendingChanges(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var transaction = await session.Begin(api);

        session.Add(NewOrder(id));
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(scenario.Statements).IsEqualTo($"BEGIN\n{InsertOrder}\nCOMMIT");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchJoinsTheExplicitTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var transaction = await session.Begin(api);

        session.Add(NewOrder(first));
        session.Add(NewOrder(second));
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\nBATCH {InsertOrder}; {InsertOrder}\nCOMMIT");

        await Assert.That(await scenario.Orders.FindAsync(first)).IsNotNull();
        await Assert.That(await scenario.Orders.FindAsync(second)).IsNotNull();
    }

    /// <summary>
    /// ADR-0006, Decision 10: PostgreSQL aborts the transaction when a statement in it fails, and
    /// then answers COMMIT with a rollback, without an error. So a driver error in Get makes the
    /// transaction rollback-only, and its commit throws instead of reporting a commit.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    [NotInParallel(ParcelTable.LockKey)]
    public async Task ADriverErrorInGetMakesTheTransactionRollbackOnly(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(
            _database,
            lockTimeout: TimeSpan.FromMilliseconds(100)
        );

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await using (await scenario.Parcels.LockAsync())
        {
            // The SELECT waits for the table lock until lock_timeout fails it on the server.
            var error = await Assert
                .That(async () => await session.Get<Parcel, Guid>(api, Guid.NewGuid()))
                .Throws<PostgresException>();

            await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.LockNotAvailable);
        }

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");

        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert.That(scenario.Statements).IsEqualTo($"BEGIN\n{SelectParcel}\nROLLBACK");
    }

    /// <summary>
    /// ADR-0006, Decision 3: a session keeps one connection from its first use to its dispose.
    /// Npgsql learns that the server ended the backend at the next statement, which fails, and then
    /// reports the connection as no longer open; the session refuses from then on instead of opening
    /// a second connection the user's work would silently continue on.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASessionNeverReopensAConnectionTheServerEnded(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        _ = await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid()));

        await Assert.That(await scenario.Backends.CountAsync()).IsEqualTo(1L);

        await scenario.Backends.TerminateAsync();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid())))
            .Throws<NpgsqlException>();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("a session never reopens it");

        await Assert.That(await scenario.Backends.CountAsync()).IsEqualTo(0L);
    }

    /// <summary>
    /// ADR-0006, Decision 3: a first open the server refused leaves the session's connection created
    /// and not opened, and the next operation opens that same connection object again, which
    /// Npgsql accepts after a failed open.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    [NotInParallel(LoginRoles)]
    public async Task AFirstOpenTheServerRefusedIsRetriedByTheNextOperation(SessionApi api)
    {
        await using var role = await LoginRole.CreateAsync(_database.DataSource);
        await using var scenario = NpgsqlScenario.Open(_database, role: role);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", null);
        await role.DisallowLoginAsync();

        var error = await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(id)))
            .Throws<PostgresException>();

        await Assert
            .That(error!.SqlState)
            .IsEqualTo(PostgresErrorCodes.InvalidAuthorizationSpecification);

        await role.AllowLoginAsync();

        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(id))).IsNotNull();
    }

    [Test]
    public async Task ACancelledTokenSendsNothing()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();
        session.Add(NewOrder(id));

        await Assert
            .That(async () =>
                await session.GetAsync<Order, OrderId>(
                    OrderId.From(Guid.NewGuid()),
                    cancelled.Token
                )
            )
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await session.FlushAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Statements).IsEqualTo("");

        // The add is still pending.
        await session.FlushAsync();

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    [Test]
    public async Task CancellingABlockedFlushKeepsTheChangePending()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.GetAsync<Order, OrderId>(OrderId.From(id));

        order!.Annotate("keep upright");

        await using (await scenario.Orders.LockAsync(id))
        {
            // The UPDATE waits for the row lock until the token cancels it on the server. It runs alone,
            // in autocommit: the server cancels the statement and the connection stays open, so the
            // change stays pending and the session usable.
            await AssertCancelledWhileBlockedAsync(scenario, session);
        }

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("fragile");

        await session.FlushAsync();

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("keep upright");
    }

    [Test]
    public async Task CancellingABlockedBatchAppliesNothingAndKeepsEveryChangePending()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var free = Guid.NewGuid();
        var locked = Guid.NewGuid();

        await scenario.Orders.InsertAsync(free, "draft", "fragile");
        await scenario.Orders.InsertAsync(locked, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var freeOrder = await session.GetAsync<Order, OrderId>(OrderId.From(free));
        var lockedOrder = await session.GetAsync<Order, OrderId>(OrderId.From(locked));

        freeOrder!.Annotate("keep upright");
        lockedOrder!.Annotate("keep upright");

        await using (await scenario.Orders.LockAsync(locked))
        {
            // The batch's first UPDATE applies, the second waits for the row lock until the token
            // cancels it on the server (57014). The connection stays open, so the whole batch
            // rolled back as one implicit transaction and both changes stay pending.
            await AssertCancelledWhileBlockedAsync(scenario, session);
        }

        await Assert.That((await scenario.Orders.FindAsync(free))!.Notes).IsEqualTo("fragile");

        await session.FlushAsync();

        await Assert.That((await scenario.Orders.FindAsync(free))!.Notes).IsEqualTo("keep upright");

        await Assert
            .That((await scenario.Orders.FindAsync(locked))!.Notes)
            .IsEqualTo("keep upright");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADuplicateKeyOnASingleInsertKeepsItPendingAndTheSessionUsable(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();
        var otherId = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "fragile");
        await scenario.Orders.InsertAsync(otherId, "draft", null);

        await using var session = scenario.Factory.OpenSession();

        session.Add(NewOrder(id));

        // The server rejects the INSERT (23505), so it applied nothing: the add stays pending.
        var error = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);

        var other = await session.Get<Order, OrderId>(api, OrderId.From(otherId));

        await Assert.That(other).IsNotNull();

        await Assert.That(async () => await session.Flush(api)).Throws<PostgresException>();

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"{InsertOrder}\n{SelectOrder}\n{InsertOrder}");

        await Assert.That((await scenario.Orders.FindAsync(id))!.Status).IsEqualTo("placed");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ParametersAreGenericNpgsqlParameters(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var order = NewOrder(id);

        session.Add(order);
        await session.Flush(api);
        order.Annotate("keep upright");
        await session.Flush(api);

        var parameters = scenario.Binder.Parameters;

        // The INSERT binds every column in ordinal order; the UPDATE binds notes, the next version, the key
        // and the current version.
        await Assert
            .That(string.Join(" | ", parameters.Select(Describe)))
            .IsEqualTo(
                $"Guid:{id} | String:2026-0042 | String:draft | String:NULL | NULL:TimestampTz | Int32:0 | Decimal:99.9 | String:BRL | NULL:Uuid | String:keep upright | Int32:1 | Guid:{id} | Int32:0"
            );

        // Unnamed, so Npgsql sends the positional $n placeholders as written.
        await Assert.That(parameters.All(parameter => parameter.ParameterName == "")).IsTrue();
    }

    [Test]
    public async Task ATypedNullHasTheTypeOfANonNullValue()
    {
        var types = new List<string>
        {
            await TypesOfAsync(true),
            await TypesOfAsync((byte)1),
            await TypesOfAsync((sbyte)1),
            await TypesOfAsync((short)1),
            await TypesOfAsync(1),
            await TypesOfAsync(1L),
            await TypesOfAsync(1f),
            await TypesOfAsync(1d),
            await TypesOfAsync(1m),
            await TypesOfAsync('c'),
            await TypesOfAsync(Guid.NewGuid()),
            await TypesOfAsync(PlacedAt),
            await TypesOfAsync(new DateOnly(2026, 12, 3)),
            await TypesOfAsync(new TimeOnly(10, 30)),
            await TypesOfAsync(TimeSpan.FromMinutes(5)),
            await TypesOfAsync("text"),
            await TypesOfAsync(new byte[] { 1 }),
            await TypesOfAsync(7u),
        };

        await Assert
            .That(string.Join('\n', types))
            .IsEqualTo(
                """
                Boolean: boolean | boolean
                Byte: smallint | smallint
                SByte: smallint | smallint
                Int16: smallint | smallint
                Int32: integer | integer
                Int64: bigint | bigint
                Single: real | real
                Double: double precision | double precision
                Decimal: numeric | numeric
                Char: text | text
                Guid: uuid | uuid
                DateTimeOffset: timestamp with time zone | timestamp with time zone
                DateOnly: date | date
                TimeOnly: time without time zone | time without time zone
                TimeSpan: interval | interval
                String: text | text
                Byte[]: bytea | bytea
                UInt32: xid | xid
                """
            );
    }

    /// <summary>
    /// The premise of <see cref="WriteBatching.Atomic"/> for Npgsql, asserted against the
    /// driver itself: a batch outside a transaction goes behind one Sync, so PostgreSQL runs it as
    /// one implicit transaction and a failing statement rolls back the ones before it. Error
    /// barriers (a Sync per statement) break that, which is why Torpor never enables them.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ABatchOutsideATransactionIsAllOrNothingUnlessErrorBarriersSplitIt(
        bool errorBarriers
    )
    {
        var first = Guid.NewGuid();
        var duplicate = Guid.NewGuid();
        var third = Guid.NewGuid();

        await new OrderTable(_database.DataSource).InsertAsync(duplicate, "placed", null);

        await using var connection = await _database.DataSource.OpenConnectionAsync();
        await using var batch = new NpgsqlBatch(connection) { EnableErrorBarriers = errorBarriers };

        foreach (var id in new[] { first, duplicate, third })
        {
            var command = new NpgsqlBatchCommand(
                "INSERT INTO orders (id, number, status, version, total_amount, total_currency) "
                    + "VALUES ($1, '2026-0042', 'draft', 0, 1, 'BRL')"
            );

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
            batch.BatchCommands.Add(command);
        }

        var error = await Assert
            .That(async () => await batch.ExecuteNonQueryAsync())
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);

        var orders = new OrderTable(_database.DataSource);
        var firstStored = await orders.FindAsync(first) is not null;
        var thirdStored = await orders.FindAsync(third) is not null;

        // Without barriers: the first INSERT rolled back and the third never ran. With barriers,
        // each statement commits on its own, so the first and the third persist around the failure.
        await Assert.That(firstStored).IsEqualTo(errorBarriers);
        await Assert.That(thirdStored).IsEqualTo(errorBarriers);
    }

    /// <summary>Runs <paramref name="sql"/> with one key parameter and reads its only row.</summary>
    private async Task<TEntity> ReadReversedAsync<TKey, TEntity>(
        string sql,
        TKey key,
        Func<DbDataReader, TEntity> read
    )
        where TKey : notnull
    {
        await using var command = _database.DataSource.CreateCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<TKey> { TypedValue = key });

        await using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
        {
            throw new InvalidOperationException($"No row for {key}.");
        }

        return read(reader);
    }

    /// <summary>A lower-case topic code of its own, so scenarios run in parallel and on a reused database.</summary>
    private static string TopicCode() => $"topic-{Guid.NewGuid():N}";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingALoadedEntityRemovesItsRowOnFlush(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        session.Delete(order!);

        // Marked, not sent: the row is still there until the flush.
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(id))).IsNull();

        await session.Flush(api);
        await session.Flush(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"{SelectOrder}\n{SelectOrderLines}\n{DeleteOrder}");

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();
        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(id))).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingANewUnflushedEntitySendsNoSql(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var order = NewOrder(id);

        session.Add(order);
        session.Delete(order);
        await session.Flush(api);

        await Assert.That(scenario.Statements).IsEqualTo("");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnUntrackedInstanceDeletesTheRowByItsIdentifier(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();

        session.Delete(NewOrder(id));
        await session.Flush(api);

        // The cascade first loads the lines the database holds for the instance, then the DELETE.
        await Assert.That(scenario.Statements).IsEqualTo($"{SelectOrderLines}\n{DeleteOrder}");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteInAnExplicitTransactionCommitsWithIt(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        session.Delete(order!);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();

        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{SelectOrder}\n{SelectOrderLines}\n{DeleteOrder}\nCOMMIT");

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARolledBackDeleteLeavesTheRow(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        session.Delete(order!);
        await session.Flush(api);
        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{SelectOrder}\n{SelectOrderLines}\n{DeleteOrder}\nROLLBACK");

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushSendsTheInsertTheUpdateAndTheDeleteInOneBatchInThatOrder(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var updated = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        var added = Guid.NewGuid();

        await scenario.Orders.InsertAsync(updated, "draft", "fragile");
        await scenario.Orders.InsertAsync(deleted, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var toUpdate = await session.Get<Order, OrderId>(api, OrderId.From(updated));
        var toDelete = await session.Get<Order, OrderId>(api, OrderId.From(deleted));

        // Written in the opposite order of the flush's.
        session.Delete(toDelete!);
        toUpdate!.Annotate("keep upright");
        session.Add(NewOrder(added));
        await session.Flush(api);

        var update = UpdateNotes;

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"{SelectOrder}\n{SelectOrder}\n{SelectOrderLinesOfOrders}\nBEGIN\nBATCH {InsertOrder}; {update}; {DeleteOrder}\nCOMMIT"
            );

        await Assert.That(await scenario.Orders.FindAsync(added)).IsNotNull();

        await Assert
            .That((await scenario.Orders.FindAsync(updated))!.Notes)
            .IsEqualTo("keep upright");

        await Assert.That(await scenario.Orders.FindAsync(deleted)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedBatchKeepsTheDeletePendingAndTheRetrySendsIt(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var victim = Guid.NewGuid();
        var duplicate = Guid.NewGuid();

        await scenario.Orders.InsertAsync(victim, "draft", "fragile");
        await scenario.Orders.InsertAsync(duplicate, "placed", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(victim));

        session.Delete(order!);
        session.Add(NewOrder(duplicate));

        var error = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        // The insert failed, so the batch applied nothing: the victim's row is still there.
        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(await scenario.Orders.FindAsync(victim)).IsNotNull();

        await scenario.Orders.DeleteAsync(duplicate);
        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(victim)).IsNull();
        await Assert.That(await scenario.Orders.FindAsync(duplicate)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACustomerAndItsOrderAreInsertedParentFirstUnderTheForeignKey(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var customerId = CustomerId.From(Guid.NewGuid());
        var orderId = OrderId.From(Guid.NewGuid());
        var customer = new Customer(customerId, "Ana");
        var order = NewOrder(orderId);

        order.PlaceFor(customer);

        await using (var session = scenario.Factory.OpenSession())
        {
            // The child first: only the flush order keeps the foreign key satisfied.
            session.Add(order);
            session.Add(customer);
            await session.Flush(api);
        }

        await using (var reload = scenario.Factory.OpenSession())
        {
            var loaded = await reload.Get<Order, OrderId>(api, orderId);

            // The key reads without a query; the customer is a key-only reference until it is loaded.
            await Assert.That(loaded!.CustomerId).IsEqualTo(customerId);
            await Assert.That(loaded.Customer.IsLoaded).IsFalse();

            var customerLoaded = await reload.Get<Customer, CustomerId>(api, customerId);

            await Assert.That(customerLoaded!.Name).IsEqualTo("Ana");

            reload.Delete(loaded);
            reload.Delete(customerLoaded);
            await reload.Flush(api);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOrderIsDeletedBeforeItsCustomerWhateverTheDeleteOrder(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var customerId = CustomerId.From(Guid.NewGuid());
        var orderId = OrderId.From(Guid.NewGuid());
        var customer = new Customer(customerId, "Ana");
        var order = NewOrder(orderId);

        order.PlaceFor(customer);

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(customer);
            session.Add(order);
            await session.Flush(api);
        }

        await using var deleting = scenario.Factory.OpenSession();

        // The child is loaded first, so its tracker is created first: only the ranks, not the
        // creation order, can put its DELETE before the parent's.
        var loadedOrder = await deleting.Get<Order, OrderId>(api, orderId);
        var loadedCustomer = await deleting.Get<Customer, CustomerId>(api, customerId);

        // The parent is marked first; deleting it first would violate the constraint.
        deleting.Delete(loadedCustomer!);
        deleting.Delete(loadedOrder!);
        await deleting.Flush(api);

        await Assert.That(await deleting.Get<Order, OrderId>(api, orderId)).IsNull();
        await Assert.That(await deleting.Get<Customer, CustomerId>(api, customerId)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoSessionsUpdatingTheSameRowTheSecondFails(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var first = scenario.Factory.OpenSession();
        await using var second = scenario.Factory.OpenSession();
        var firstOrder = await first.Get<Order, OrderId>(api, OrderId.From(id));
        var secondOrder = await second.Get<Order, OrderId>(api, OrderId.From(id));

        firstOrder!.Annotate("first wins");
        await first.Flush(api);

        secondOrder!.Annotate("second loses");

        var stale = await Assert
            .That(async () => await second.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(id));

        var row = await scenario.Orders.FindAsync(id);

        await Assert.That(row!.Notes).IsEqualTo("first wins");
        await Assert.That(row.Version).IsEqualTo(1);

        // The failed flush wrote nothing and did not discard the session: it still reads.
        await Assert.That(secondOrder.Version).IsEqualTo(0);
        await Assert.That(await second.Get<Order, OrderId>(api, OrderId.From(id))).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheVersionIncrementsInTheDatabaseOnEachUpdate(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        for (var update = 1; update <= 3; update++)
        {
            order!.Annotate($"note {update}");
            await session.Flush(api);

            await Assert.That(order.Version).IsEqualTo(update);
            await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(update);
        }

        // A flush with nothing to write leaves the version alone.
        await session.Flush(api);

        await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteOfAStaleEntityFails(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var first = scenario.Factory.OpenSession();
        await using var second = scenario.Factory.OpenSession();
        var firstOrder = await first.Get<Order, OrderId>(api, OrderId.From(id));
        var secondOrder = await second.Get<Order, OrderId>(api, OrderId.From(id));

        firstOrder!.Annotate("changed meanwhile");
        await first.Flush(api);

        second.Delete(secondOrder!);

        await Assert.That(async () => await second.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingARowAnotherSessionDeletedFails(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await scenario.Orders.DeleteAsync(id);
        session.Delete(order!);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushWithAStaleAndAFreshUpdateWritesNeither(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var stale = Guid.NewGuid();
        var fresh = Guid.NewGuid();

        await scenario.Orders.InsertAsync(stale, "draft", "fragile");
        await scenario.Orders.InsertAsync(fresh, "draft", "fragile");

        await using var first = scenario.Factory.OpenSession();
        await using var second = scenario.Factory.OpenSession();
        var firstStale = await first.Get<Order, OrderId>(api, OrderId.From(stale));
        var secondFresh = await second.Get<Order, OrderId>(api, OrderId.From(fresh));
        var secondStale = await second.Get<Order, OrderId>(api, OrderId.From(stale));

        firstStale!.Annotate("first wins");
        await first.Flush(api);

        // One batch of two writes, the fresh one first: the stale one makes it roll back with it.
        secondFresh!.Annotate("never written");
        secondStale!.Annotate("never written either");

        await Assert.That(async () => await second.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That((await scenario.Orders.FindAsync(stale))!.Notes).IsEqualTo("first wins");
        await Assert.That((await scenario.Orders.FindAsync(fresh))!.Notes).IsEqualTo("fragile");
        await Assert.That((await scenario.Orders.FindAsync(fresh))!.Version).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingTheCustomersOfManyOrdersLoadsTheDistinctKeysWithOneStatement(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ana = new Customer(CustomerId.From(Guid.NewGuid()), "Ana");
        var bia = new Customer(CustomerId.From(Guid.NewGuid()), "Bia");
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var orders = new[] { NewOrder(ids[0]), NewOrder(ids[1]), NewOrder(ids[2]) };

        orders[0].PlaceFor(ana);
        orders[1].PlaceFor(bia);
        orders[2].PlaceFor(ana);

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(ana);
            session.Add(bia);

            foreach (var order in orders)
            {
                session.Add(order);
            }

            await session.Flush(api);
        }

        await using var reload = scenario.Factory.OpenSession();

        var query = reload
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids.Select(OrderId.From).ToArray()))
            .OrderBy(OrderColumns.Number);

        var listed = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert.That(listed.All(order => !order.Customer.IsLoaded)).IsTrue();

        await reload.Initialize(api, listed, OrderAssociations.Customer);

        await Assert.That(listed.All(order => order.Customer.IsLoaded)).IsTrue();
        await Assert
            .That(string.Join(",", listed.Select(order => order.Customer.Target.Name).Order()))
            .IsEqualTo("Ana,Ana,Bia");

        // The two orders of Ana share one customer instance, which the session tracks.
        var anas = listed.Where(order => order.Customer.Target.Name == "Ana").ToList();

        await Assert.That(anas[0].Customer.Target).IsSameReferenceAs(anas[1].Customer.Target);

        foreach (var order in listed)
        {
            reload.Delete(order);
        }

        foreach (var customer in listed.Select(order => order.Customer.Target).Distinct())
        {
            reload.Delete(customer);
        }

        await reload.Flush(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RePointingAnOrderUpdatesOnlyItsForeignKey(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var firstId = CustomerId.From(Guid.NewGuid());
        var secondId = CustomerId.From(Guid.NewGuid());
        var orderId = OrderId.From(Guid.NewGuid());
        var order = NewOrder(orderId);

        order.PlaceFor(new Customer(firstId, "Ana"));

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(order.Customer.Target);
            session.Add(new Customer(secondId, "Bia"));
            session.Add(order);
            await session.Flush(api);
        }

        await using var repoint = scenario.Factory.OpenSession();
        var loaded = (await repoint.Get<Order, OrderId>(api, orderId))!;
        var second = (await repoint.Get<Customer, CustomerId>(api, secondId))!;
        var before = scenario.Statements;

        loaded.PlaceFor(second);
        await repoint.Flush(api);

        await Assert
            .That(scenario.Statements[before.Length..].Trim())
            .IsEqualTo(
                "UPDATE \"orders\" SET \"customer_id\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4"
            );

        await using var reload = scenario.Factory.OpenSession();

        await Assert
            .That((await reload.Get<Order, OrderId>(api, orderId))!.CustomerId)
            .IsEqualTo(secondId);

        reload.Delete((await reload.Get<Order, OrderId>(api, orderId))!);
        reload.Delete((await reload.Get<Customer, CustomerId>(api, firstId))!);
        reload.Delete((await reload.Get<Customer, CustomerId>(api, secondId))!);
        await reload.Flush(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOrderPointingToAMissingCustomerIsRejectedByTheForeignKey(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var order = NewOrder(Guid.NewGuid());

        // The customer is neither tracked nor in the database: Torpor does not check, the constraint does.
        order.PlaceFor(new Customer(CustomerId.From(Guid.NewGuid()), "Ghost"));

        await using var session = scenario.Factory.OpenSession();

        session.Add(order);

        var error = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.ForeignKeyViolation);
    }

    private static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

    /// <summary>
    /// Describes a parameter by its generic type and value; a value-type NULL is a non-generic
    /// parameter, described by its <see cref="NpgsqlParameter.NpgsqlDbType"/>.
    /// </summary>
    private static string Describe(NpgsqlParameter parameter) =>
        parameter switch
        {
            NpgsqlParameter<Guid> guid => $"Guid:{guid.TypedValue}",
            NpgsqlParameter<string> text => $"String:{text.TypedValue ?? "NULL"}",
            NpgsqlParameter<int> number => $"Int32:{number.TypedValue}",
            NpgsqlParameter<decimal> amount =>
                $"Decimal:{amount.TypedValue.ToString(CultureInfo.InvariantCulture)}",
            { Value: DBNull } when parameter.GetType() == typeof(NpgsqlParameter) =>
                $"NULL:{parameter.NpgsqlDbType}",
            _ => $"unexpected {parameter.GetType().Name}",
        };

    /// <summary>
    /// The PostgreSQL type of a <typeparamref name="T"/> value and of a NULL of <typeparamref name="T"/>,
    /// as bound by the Npgsql binder, in a statement that gives the server no other hint.
    /// </summary>
    private async Task<string> TypesOfAsync<T>(T value)
        where T : notnull
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT pg_typeof($1)::text, pg_typeof($2)::text, $2 IS NULL"
        );

        NpgsqlParameterBinder.Instance.Add(command.Parameters, value);
        NpgsqlParameterBinder.Instance.AddNull<T>(command.Parameters);

        await using var reader = await command.ExecuteReaderAsync();

        await reader.ReadAsync();

        var isNull = reader.GetBoolean(2) ? "" : " (not NULL)";

        return $"{typeof(T).Name}: {reader.GetString(0)} | {reader.GetString(1)}{isNull}";
    }

    /// <summary>
    /// Cancels a flush only once the server says its UPDATE waits for the lock. A timer can fire
    /// before the statement reaches the server: the driver then has no answer from the server to
    /// report, and the session rightly discards itself, its outcome unknown.
    /// </summary>
    private static async Task AssertCancelledWhileBlockedAsync(
        NpgsqlScenario scenario,
        ISession session
    )
    {
        using var cancellation = new CancellationTokenSource();
        var flush = session.FlushAsync(cancellation.Token).AsTask();

        await scenario.Backends.WaitForLockWaitAsync("UPDATE", flush, TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();

        await Assert.That(async () => await flush).Throws<OperationCanceledException>();
    }
}
