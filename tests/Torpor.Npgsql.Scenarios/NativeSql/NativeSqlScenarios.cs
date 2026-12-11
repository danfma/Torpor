using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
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
/// Native SQL scalars and commands against a real PostgreSQL (ADR-0006, Decisions 3, 4, 6, 9 and
/// 10): holes as parameters, single-column results, <see cref="FlushMode"/> and the implicit
/// transaction, the query lifecycle, and the rollback-only boundary. A suite inherits them with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class NativeSqlScenarios
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    private const string CountOrder = "SELECT count(*) FROM orders WHERE id = $1";

    private const string RollbackOnly =
        "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it.";

    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 30, 15, TimeSpan.Zero);

    private readonly ScenarioDatabase _database;

    protected NativeSqlScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryHoleIsAParameterInTheDriversPlaceholderStyle(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        var notes = "fragile'; DROP TABLE orders; --";

        await scenario.Orders.InsertAsync(id, "placed", notes);

        var count = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM orders WHERE id = {id} AND number = {OrderNumber.From("2026-0042")} AND status = {OrderStatus.Placed} AND notes = {notes}"
            )
            .UniqueResult<long>(api);

        await Assert.That(count).IsEqualTo(1L);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                "SELECT count(*) FROM orders WHERE id = $1 AND number = $2 AND status = $3 AND notes = $4"
            );

        // The value objects bind through their converters; the string is a parameter, never text.
        await Assert
            .That(string.Join(" | ", scenario.Binder.Parameters.Select(Describe)))
            .IsEqualTo($"Guid:{id} | String:2026-0042 | String:placed | String:{notes}");
    }

    /// <summary>
    /// ADR-0006, Decision 4: a concrete <c>X?</c> hole takes the <c>struct</c> overload and binds
    /// the typed NULL of <c>X</c>, so <c>{(int?)null} IS NULL</c> needs no cast; a value object's
    /// NULL binds the NULL of its provider type.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableHolesBindTheirValueOrATypedNull(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        int? missing = null;
        int? five = 5;
        OrderNumber? noNumber = null;

        var isNull = await session
            .CreateSQLQuery($"SELECT {missing} IS NULL AND {noNumber} IS NULL")
            .UniqueResult<bool>(api);

        var sum = await session.CreateSQLQuery($"SELECT {five} + 1").UniqueResult<int>(api);

        await Assert.That(isNull).IsTrue();
        await Assert.That(sum).IsEqualTo(6);

        await Assert
            .That(string.Join(" | ", scenario.Binder.Parameters.Select(Describe)))
            .IsEqualTo("NULL:Integer | NULL:Text | Int32:5");
    }

    /// <summary>
    /// ADR-0006, Decision 4: a generic helper whose unconstrained <c>T</c> is <c>int?</c> or <c>uint?</c> binds
    /// through the core's nullable set; a <c>Nullable&lt;X&gt;</c> outside it throws before any I/O.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGenericHoleOfANullableBindsThroughTheCoreSet(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        var nullIsNull = await IsNull<int?>(session, null).UniqueResult<bool>(api);
        var sevenIsNull = await IsNull<int?>(session, 7).UniqueResult<bool>(api);
        var noVersionIsNull = await IsNull<uint?>(session, null).UniqueResult<bool>(api);
        var versionIsNull = await IsNull<uint?>(session, 7u).UniqueResult<bool>(api);

        await Assert.That(nullIsNull).IsTrue();
        await Assert.That(sevenIsNull).IsFalse();
        await Assert.That(noVersionIsNull).IsTrue();
        await Assert.That(versionIsNull).IsFalse();

        await Assert
            .That(() => IsNull<ushort?>(session, (ushort)7))
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.UInt16?");

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                "SELECT $1 IS NULL\nSELECT $1 IS NULL\nSELECT $1 IS NULL\nSELECT $1 IS NULL"
            );
    }

    /// <summary>
    /// ADR-0006, D5: a non-nullable value type cannot represent "no value", so no row and an SQL
    /// NULL both throw; its nullable and a reference type return null.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOfAValueTypeRefusesNoRowAndNull(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT NULL::int").UniqueResult<int>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(
                "UniqueResult<System.Int32>() read an SQL NULL, which the non-nullable System.Int32 cannot represent. Read it as System.Int32? to get null."
            );

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 WHERE false").UniqueResult<int>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("found no row");

        await Assert
            .That(await session.CreateSQLQuery($"SELECT NULL::int").UniqueResult<int?>(api))
            .IsNull();

        await Assert
            .That(await session.CreateSQLQuery($"SELECT 1 WHERE false").UniqueResult<int?>(api))
            .IsNull();

        await Assert
            .That(await session.CreateSQLQuery($"SELECT NULL::text").UniqueResult<string>(api))
            .IsNull();

        await Assert
            .That(await session.CreateSQLQuery($"SELECT 42").UniqueResult<int?>(api))
            .IsEqualTo(42);
    }

    /// <summary>Parity (observed: <c>TwoEqualScalarRowsThrow</c>): two rows throw, even of equal values.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoRowsThrowNonUniqueResult(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 UNION ALL SELECT 1").UniqueResult<int>(api)
            )
            .Throws<NonUniqueResultException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ListReadsTheSingleColumnOfEveryRow(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var count = 3;

        var numbers = await session
            .CreateSQLQuery($"SELECT g FROM generate_series(1, {count}) AS g ORDER BY g")
            .List<int>(api);

        var withNull = await session
            .CreateSQLQuery($"SELECT x FROM (VALUES (1), (NULL)) AS t(x)")
            .List<int?>(api);

        var words = await session
            .CreateSQLQuery($"SELECT x FROM (VALUES ('a'), (NULL)) AS t(x)")
            .List<string>(api);

        var none = await session.CreateSQLQuery($"SELECT 1 WHERE false").List<int>(api);

        await Assert.That(string.Join(",", numbers)).IsEqualTo("1,2,3");
        await Assert.That(string.Join(",", withNull.Select(Text))).IsEqualTo("1,NULL");
        await Assert.That(string.Join(",", words.Select(Text))).IsEqualTo("a,NULL");
        await Assert.That(none.Count).IsEqualTo(0);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT x FROM (VALUES (1), (NULL)) AS t(x)")
                    .List<int>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read an SQL NULL in row 2");
    }

    /// <summary>
    /// ADR-0006, Decisions 6 and 12: a single-column result is checked once the statement executed,
    /// before the first row, so an empty result with two columns fails too.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AResultOfSeveralColumnsIsRejectedEvenWhenEmpty(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 AS a, 2 AS b WHERE false").List<int>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(
                "List<System.Int32>() reads a result of exactly one column, but the statement returned 2 columns (a, b). Select one column, or read an entity with AddEntity<T>()."
            );

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 AS a, 2 AS b").UniqueResult<int>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("2 columns (a, b)");
    }

    /// <summary>
    /// ADR-0006, Decision 5: the scenario mappings register two converters for <c>OrderId</c>, so
    /// it is ambiguous; its hole throws while the query is built, naming both, and nothing is sent.
    /// </summary>
    [Test]
    public async Task AnAmbiguousValueObjectHoleThrowsWhileTheQueryIsBuilt()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = OrderId.From(Guid.NewGuid());

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = {id}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Ordering.Domain.Orders.OrderId' is ambiguous");

        // The session is unaffected.
        await Assert.That(session.CreateSQLQuery($"SELECT 1").UniqueResult<int>()).IsEqualTo(1);
        await Assert.That(scenario.Statements).IsEqualTo("SELECT 1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMappedEntityTypeIsRejectedBeforeAnyIo(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").List<Order>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(
                "'Ordering.Domain.Orders.Order' is a mapped entity, not a single value: read it with AddEntity<Order>(), and bind its identifier rather than the entity."
            );

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").UniqueResult<Order>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("AddEntity<Order>()");

        await Assert.That(scenario.Statements).IsEqualTo("");
    }

    /// <summary>ADR-0006, Decision 4: a scalar read of a <c>Nullable&lt;X&gt;</c> outside the core's set throws before any I/O.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnsupportedNullableScalarThrowsBeforeAnyIo(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.CreateSQLQuery($"SELECT 1").UniqueResult<ushort?>(api))
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.UInt16?");

        await Assert.That(scenario.Statements).IsEqualTo("");
    }

    /// <summary>
    /// ADR-0030, Decisions 1 and 2: a <c>uint</c> is a provider type. A row's <c>xmin</c> reads as a
    /// <c>uint?</c> (null for no row), and a <c>uint</c> hole binds as <c>xid</c>, so the version
    /// compares with <c>xmin</c> in native SQL; an array or a list of them binds as <c>xid[]</c>, and a
    /// NULL as an <c>xid</c> NULL.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowVersionReadsAsAUintAndBindsAsAnXid(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();
        uint? none = null;

        await scenario.Orders.InsertAsync(id, "placed", null);

        var version = await session
            .CreateSQLQuery($"SELECT xmin FROM orders WHERE id = {id}")
            .UniqueResult<uint?>(api);
        var missing = await session
            .CreateSQLQuery($"SELECT xmin FROM orders WHERE id = {Guid.NewGuid()}")
            .UniqueResult<uint?>(api);
        var listed = await session
            .CreateSQLQuery($"SELECT xmin FROM orders WHERE id = {id}")
            .List<uint?>(api);
        var current = version!.Value;
        var matched = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = {id} AND xmin = {current}")
            .UniqueResult<long>(api);
        var amongArray = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM orders WHERE id = {id} AND xmin = ANY({new[] { current + 1, current }})"
            )
            .UniqueResult<long>(api);
        var amongList = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM orders WHERE id = {id} AND xmin = ANY({new List<uint?> { none, current }})"
            )
            .UniqueResult<long>(api);
        var nullType = await session
            .CreateSQLQuery($"SELECT pg_typeof({none})::text")
            .UniqueResult<string>(api);

        await Assert.That(missing).IsNull();
        await Assert.That(listed.Count).IsEqualTo(1);
        await Assert.That(listed[0]).IsEqualTo(version);
        await Assert.That(matched).IsEqualTo(1L);
        await Assert.That(amongArray).IsEqualTo(1L);
        await Assert.That(amongList).IsEqualTo(1L);
        await Assert.That(nullType).IsEqualTo("xid");
    }

    /// <summary>ADR-0006, Decision 6: a nullable <see cref="DateTimeOffset"/> reads through the core's set, also under Native AOT.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultReadsANullableDateTimeOffset(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        var placed = await session
            .CreateSQLQuery($"SELECT {PlacedAt}")
            .UniqueResult<DateTimeOffset?>(api);

        var missing = await session
            .CreateSQLQuery($"SELECT NULL::timestamptz")
            .UniqueResult<DateTimeOffset?>(api);

        await Assert.That(placed).IsEqualTo(PlacedAt);
        await Assert.That(missing).IsNull();
    }

    /// <summary>
    /// ADR-0006, D2 option (iii): without a transaction, a query that has changes to write runs the
    /// flush and the statement in one implicit transaction; on success it commits and accepts the
    /// writes, so a later flush sends nothing.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AutoFlushRunsBeforeAQueryInOneImplicitTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        var count = await CountOrders(session, id).UniqueResult<long>(api);

        await session.Flush(api);

        await Assert.That(count).IsEqualTo(1L);
        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\n{CountOrder}\nCOMMIT");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>A clean session runs the statement alone, in autocommit: no transaction, one round trip.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WithNothingPendingTheStatementRunsAloneInAutocommit(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        _ = await CountOrders(session, id).UniqueResult<long>(api);
        _ = await session
            .CreateSQLQuery($"UPDATE orders SET notes = NULL WHERE id = {id}")
            .ExecuteUpdate(api);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"{CountOrder}\nUPDATE orders SET notes = NULL WHERE id = $1");
    }

    /// <summary>
    /// ADR-0006, D2 option (iii): a query that fails after the auto-flush rolls the implicit
    /// transaction back, so nothing is committed and the change stays pending for a later flush.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedQueryAfterTheAutoFlushCommitsNothingAndKeepsTheChangePending(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        var error = await Assert
            .That(async () => await session.CreateSQLQuery($"SELECT 1 / 0").UniqueResult<int>(api))
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.DivisionByZero);
        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nSELECT 1 / 0\nROLLBACK");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>
    /// ADR-0006, D2 option (iii): a failure on the client after the statement succeeded on the
    /// server (here a second row for <c>UniqueResult</c>) still rolls the implicit transaction back,
    /// so the auto-flushed write is not committed and stays pending.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AClientSideFailureAfterTheAutoFlushRollsBackAndKeepsTheChangePending(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 UNION ALL SELECT 2").UniqueResult<int>(api)
            )
            .Throws<NonUniqueResultException>();

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nSELECT 1 UNION ALL SELECT 2\nROLLBACK");

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>
    /// A statement the server cancels (57014) inside the implicit transaction of an auto-flush: the
    /// rollback runs with no token, so it completes although the caller's token is cancelled; the
    /// write stays pending and uncommitted, and the session stays usable for a later flush.
    /// </summary>
    [Test]
    public async Task AServerCancelledStatementAfterTheAutoFlushRollsBackAndKeepsTheChangePending()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        var sleep = session
            .CreateSQLQuery($"SELECT 1 FROM pg_sleep(30)")
            .UniqueResultAsync<int>(cancellation.Token)
            .AsTask();

        // Cancel once the server runs the statement, so the server cancels it (57014).
        await scenario.Backends.WaitUntilRunningAsync("SELECT 1 FROM pg_sleep");
        await cancellation.CancelAsync();

        var error = await Assert.That(async () => await sleep).Throws<OperationCanceledException>();

        await Assert
            .That((error!.InnerException as PostgresException)?.SqlState)
            .IsEqualTo(PostgresErrorCodes.QueryCanceled);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nSELECT 1 FROM pg_sleep(30)\nROLLBACK");

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await session.FlushAsync();

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>Two pending inserts go in one batch inside the implicit transaction, with the statement.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAutoFlushOfSeveralWritesBatchesThemInTheImplicitTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        session.Add(NewOrder(first));
        session.Add(NewOrder(second));

        var count = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = {first} OR id = {second}")
            .UniqueResult<long>(api);

        await Assert.That(count).IsEqualTo(2L);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"BEGIN\nBATCH {InsertOrder}; {InsertOrder}\nSELECT count(*) FROM orders WHERE id = $1 OR id = $2\nCOMMIT"
            );
    }

    /// <summary>A dirty tracked entity's update is auto-flushed in the implicit transaction, then accepted.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAutoFlushWritesADirtyEntitysUpdateBeforeTheStatement(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", null);

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        order!.Annotate("keep upright");

        var notes = await session
            .CreateSQLQuery($"SELECT notes FROM orders WHERE id = {id}")
            .UniqueResult<string>(api);

        await session.Flush(api);

        await Assert.That(notes).IsEqualTo("keep upright");

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"{SelectOrder}\nBEGIN\nUPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4\n"
                    + "SELECT notes FROM orders WHERE id = $1\nCOMMIT"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ExecuteUpdateWithPendingWritesRunsInOneImplicitTransaction(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        var affected = await session
            .CreateSQLQuery($"UPDATE orders SET notes = {"stamped"} WHERE id = {id}")
            .ExecuteUpdate(api);

        await Assert.That(affected).IsEqualTo(1);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nUPDATE orders SET notes = $1 WHERE id = $2\nCOMMIT");

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("stamped");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedExecuteUpdateAfterTheAutoFlushLeavesTheChangePending(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(NewOrder(id));

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"UPDATE orders SET version = 1 / 0 WHERE id = {id}")
                    .ExecuteUpdate(api)
            )
            .Throws<PostgresException>();

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                $"BEGIN\n{InsertOrder}\nUPDATE orders SET version = 1 / 0 WHERE id = $1\nROLLBACK"
            );

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync, FlushMode.Commit)]
    [Arguments(SessionApi.Async, FlushMode.Commit)]
    [Arguments(SessionApi.Sync, FlushMode.Manual)]
    [Arguments(SessionApi.Async, FlushMode.Manual)]
    public async Task CommitAndManualModesDoNotFlushBeforeAStatement(SessionApi api, FlushMode mode)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.FlushMode = mode;
        session.Add(NewOrder(id));

        var count = await CountOrders(session, id).UniqueResult<long>(api);

        await Assert.That(count).IsEqualTo(0L);
        await Assert.That(scenario.Statements).IsEqualTo(CountOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManualModeDoesNotFlushAtCommit(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.FlushMode = FlushMode.Manual;

        var transaction = await session.Begin(api);

        session.Add(NewOrder(id));
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(scenario.Statements).IsEqualTo("BEGIN\nCOMMIT");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();

        await session.Flush(api);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>Inside the user's transaction, the auto-flush and the statement join it; nothing is implicit.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatementJoinsTheUsersTransactionAfterTheAutoFlush(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        // Built before the transaction begins: the command enlists at execution.
        var stamp = session.CreateSQLQuery(
            $"UPDATE orders SET notes = {"stamped"} WHERE id = {id}"
        );

        var transaction = await session.Begin(api);

        session.Add(NewOrder(id));

        var affected = await stamp.ExecuteUpdate(api);

        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(affected).IsEqualTo(1);

        await Assert
            .That(scenario.Statements)
            .IsEqualTo($"BEGIN\n{InsertOrder}\nUPDATE orders SET notes = $1 WHERE id = $2\nCOMMIT");

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("stamped");
    }

    /// <summary>
    /// ADR-0006, Decision 9: a native command outside any transaction changes no tracked state, so
    /// its failure propagates and the session stays usable.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedStatementOutsideATransactionLeavesTheSessionUsable(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", null);

        var error = await Assert
            .That(async () =>
                await session.CreateSQLQuery($"UPDATE no_such_table SET x = 1").ExecuteUpdate(api)
            )
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.UndefinedTable);
        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(id))).IsNotNull();
    }

    /// <summary>
    /// ADR-0006, Decision 10 and D4: PostgreSQL aborts the transaction when a statement in it fails,
    /// so a failed native statement makes it rollback-only, and its commit throws.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedStatementInsideTheUsersTransactionMakesItRollbackOnly(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.CreateSQLQuery($"SELECT 1 / 0").UniqueResult<int>(api))
            .Throws<PostgresException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);

        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert.That(scenario.Statements).IsEqualTo("BEGIN\nSELECT 1 / 0\nROLLBACK");
    }

    /// <summary>ADR-0006, Decision 10: a failed command inside the user's transaction makes it rollback-only too.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedCommandInsideTheUsersTransactionMakesItRollbackOnly(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"UPDATE no_such_table SET x = 1").ExecuteUpdate(api)
            )
            .Throws<PostgresException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);

        await transaction.Rollback(api);
        await transaction.Close(api);
    }

    /// <summary>
    /// The exclusion half of ADR-0006, Decision 10: a failure that happens on the client, after the
    /// server ran the statement (a cardinality error, a NULL or no row for a non-nullable type, a
    /// wrong column count, a token cancelled at the call), does not touch the database transaction,
    /// so the user's transaction stays committable.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClientSideFailuresInsideTheUsersTransactionLeaveItCommittable(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();
        var id = Guid.NewGuid();
        var transaction = await session.Begin(api);

        await cancelled.CancelAsync();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 UNION ALL SELECT 2").UniqueResult<int>(api)
            )
            .Throws<NonUniqueResultException>();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT NULL::int").UniqueResult<int>(api)
            )
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 WHERE false").UniqueResult<int>(api)
            )
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT x FROM (VALUES (1), (NULL)) AS t(x)")
                    .List<int>(api)
            )
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () => await session.CreateSQLQuery($"SELECT 1 AS a, 2 AS b").List<int>(api))
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1").UniqueResultAsync<int>(cancelled.Token)
            )
            .Throws<OperationCanceledException>();

        session.Add(NewOrder(id));
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(await scenario.Orders.FindAsync(id)).IsNotNull();
    }

    /// <summary>
    /// ADR-0006, Decision 10: a cancellation during the statement reaches the server, which cancels
    /// it (57014) and aborts the transaction, so it is inside the boundary.
    /// </summary>
    [Test]
    public async Task AServerCancelledStatementMakesTheUsersTransactionRollbackOnly()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();
        using var cancellation = new CancellationTokenSource();
        var sleep = session
            .CreateSQLQuery($"SELECT 1 FROM pg_sleep(30)")
            .UniqueResultAsync<int>(cancellation.Token)
            .AsTask();

        // Cancel once the server runs the statement, so the server cancels it (57014).
        await scenario.Backends.WaitUntilRunningAsync("SELECT 1 FROM pg_sleep");
        await cancellation.CancelAsync();

        var error = await Assert.That(async () => await sleep).Throws<OperationCanceledException>();

        await Assert
            .That((error!.InnerException as PostgresException)?.SqlState)
            .IsEqualTo(PostgresErrorCodes.QueryCanceled);

        await Assert
            .That(async () => await transaction.CommitAsync())
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    /// <summary>
    /// ADR-0006, Decision 10: Npgsql reads the rest of a multi-statement result when the reader
    /// closes, so a later statement's server error surfaces there. Nothing failed before, so it
    /// propagates, and inside the user's transaction it makes it rollback-only.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACloseFailureCarriesALaterStatementsServerError(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        var error = await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1; SELECT 1 / 0").UniqueResult<int>(api)
            )
            .Throws<PostgresException>();

        await Assert.That(error!.SqlState).IsEqualTo(PostgresErrorCodes.DivisionByZero);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);

        await transaction.Rollback(api);
        await transaction.Close(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryExecutesOnce(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1");

        await Assert.That(await query.UniqueResult<int>(api)).IsEqualTo(1);

        await Assert
            .That(async () => await query.UniqueResult<int>(api))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "This query was already used: a query executes once, and AddEntity or SetResultTransformer hands it over to the query it returns. Build a new one with CreateSQLQuery."
            );

        await Assert
            .That(async () => await query.ExecuteUpdate(api))
            .Throws<InvalidOperationException>();

        await Assert.That(scenario.Statements).IsEqualTo("SELECT 1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryOfADisposedSessionThrowsBeforeAnyIo(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1");

        await session.Close(api);

        await Assert
            .That(async () => await query.UniqueResult<int>(api))
            .Throws<ObjectDisposedException>();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT {1}"))
            .Throws<ObjectDisposedException>();

        await Assert.That(scenario.Statements).IsEqualTo("");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryOfADiscardedSessionThrowsBeforeAnyIo(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"UPDATE orders SET notes = NULL WHERE false");
        var transaction = await session.Begin(api);

        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert
            .That(async () => await query.ExecuteUpdate(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT {1}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert.That(scenario.Statements).IsEqualTo("BEGIN\nROLLBACK");
    }

    /// <summary>
    /// ADR-0006, Decision 3: a decorator that prepares on one session and creates on another fails
    /// at <c>CreateSQLQuery</c>, instead of running the first session's command under the second's
    /// transaction.
    /// </summary>
    [Test]
    public async Task AHandlerPreparedByAnotherSessionIsRejected()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var prepares = scenario.Factory.OpenSession();
        await using var creates = scenario.Factory.OpenSession();
        var routing = new RoutingSession(prepares, creates);

        await Assert
            .That(() => routing.CreateSQLQuery($"SELECT {1}"))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "The query was prepared by another session. A session decorator must send PrepareSQLQuery and CreateSQLQuery to the same inner session."
            );

        await Assert.That(scenario.Statements).IsEqualTo("");
    }

    [Test]
    public async Task RoutingSessionIncludesTheCreatingSessionsPendingWritesAndClosedState()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var prepares = scenario.Factory.OpenSession();
        await using var creates = scenario.Factory.OpenSession();
        var routing = new RoutingSession(prepares, creates);

        await Assert.That(routing.IsDirty()).IsFalse();

        creates.Add(NewOrder(Guid.NewGuid()));

        await Assert.That(routing.IsDirty()).IsTrue();

        creates.Dispose();

        await Assert.That(routing.State).IsEqualTo(SessionState.Closed);
    }

    [Test]
    public async Task RoutingSessionIncludesTheCreatingSessionsFaultedState()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var prepares = scenario.Factory.OpenSession();
        await using var creates = scenario.Factory.OpenSession();
        var routing = new RoutingSession(prepares, creates);

        using var transaction = creates.BeginTransaction();

        transaction.Rollback();

        await Assert.That(routing.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task AHandlerWithNoPreparedQueryIsRejected()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => CreateFromDefaultHandler(session))
            .Throws<ArgumentException>()
            .WithParameterName("sql");

        await Assert
            .That(() => CreateTwiceFromOneHandler(session))
            .Throws<ArgumentException>()
            .WithParameterName("sql");

        await Assert.That(scenario.Statements).IsEqualTo("");
    }

    private static ISQLQuery CreateFromDefaultHandler(ISession session)
    {
        var handler = default(SqlQueryHandler);

        return session.CreateSQLQuery(ref handler);
    }

    private static ISQLQuery CreateTwiceFromOneHandler(ISession session)
    {
        var handler = new SqlQueryHandler(8, 0, session);

        handler.AppendLiteral("SELECT 1");
        _ = session.CreateSQLQuery(ref handler);

        return session.CreateSQLQuery(ref handler);
    }

    private static string Text<T>(T value) =>
        value is null ? "NULL" : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    private static ISQLQuery IsNull<T>(ISession session, T value) =>
        session.CreateSQLQuery($"SELECT {value} IS NULL");

    private static ISQLQuery CountOrders(ISession session, Guid id) =>
        session.CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = {id}");

    private static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

    /// <summary>
    /// Describes a parameter by its generic type and value; a NULL by its <see cref="NpgsqlTypes.NpgsqlDbType"/>.
    /// </summary>
    private static string Describe(NpgsqlParameter parameter) =>
        parameter switch
        {
            { Value: DBNull or null } => $"NULL:{parameter.NpgsqlDbType}",
            NpgsqlParameter<Guid> guid => $"Guid:{guid.TypedValue}",
            NpgsqlParameter<string> text => $"String:{text.TypedValue}",
            NpgsqlParameter<int> number => $"Int32:{number.TypedValue}",
            NpgsqlParameter<long> number => $"Int64:{number.TypedValue}",
            _ =>
                $"{parameter.GetType().Name}:{Convert.ToString(parameter.Value, CultureInfo.InvariantCulture)}",
        };
}
