using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A native query over the fake database (ADR-0006, Decisions 3, 4 and 9): what the handler binds,
/// that the query disposes its command exactly once whatever happens, and how the implicit
/// transaction settles failures the real database cannot inject. The PostgreSQL scenarios cover the
/// results and the flush end to end.
/// </summary>
public sealed class NativeSqlQueryTests
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8)";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task HolesBindInOrderBehindPositionalPlaceholders()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var number = 7;

        _ = session
            .CreateSQLQuery(
                $"SELECT x FROM t WHERE a = {number} AND b = {"text"} AND c = {OrderId.From(Id)}"
            )
            .ExecuteUpdate();

        var command = scenario.Database.Commands.Single();

        await Assert
            .That(command.Sql)
            .IsEqualTo("SELECT x FROM t WHERE a = $1 AND b = $2 AND c = $3");
        await Assert.That(command.ParameterText).IsEqualTo($"Int32:7 | String:text | Guid:{Id}");
    }

    /// <summary>
    /// ADR-0006, Decision 4, verified: a concrete <c>X?</c> hole takes the <c>struct</c> overload.
    /// <c>uint?</c> is outside the core's nullable set, so the unconstrained overload would throw;
    /// it binds <c>uint</c> or its NULL instead.
    /// </summary>
    [Test]
    public async Task AConcreteNullableHoleTakesTheStructOverload()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        uint? present = 7;
        uint? missing = null;

        _ = session.CreateSQLQuery($"SELECT {present}, {missing}").ExecuteUpdate();

        await Assert
            .That(scenario.Database.Commands.Single().ParameterText)
            .IsEqualTo("UInt32:7 | UInt32:NULL");
    }

    /// <summary>A text longer than the first pooled buffer (256 characters) grows it.</summary>
    [Test]
    public async Task ALongTextGrowsTheBuffer()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var value = 1;

        _ = session
            .CreateSQLQuery(
                $"SELECT {value} -- padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding\nAND {value}"
            )
            .ExecuteUpdate();

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo(
                "SELECT $1 -- padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding padding\nAND $2"
            );
    }

    /// <summary>ADR-0006, Decision 3: a hole that fails to bind disposes the command before the exception propagates.</summary>
    [Test]
    public async Task AHoleThatFailsToBindDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1 WHERE {order} IS NULL"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is a mapped entity");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExecutedQueryDisposesItsCommandOnceAndRefusesASecondExecution(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"UPDATE t SET a = 1");

        await Assert.That(await query.ExecuteUpdate(api)).IsEqualTo(1);

        await Assert
            .That(async () => await query.ExecuteUpdate(api))
            .Throws<InvalidOperationException>();

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailureBeforeTheExecutionDisposesTheCommand(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var unsupported = session.CreateSQLQuery($"SELECT 1");
        var entity = session.CreateSQLQuery($"SELECT 1");

        await Assert
            .That(async () => await unsupported.UniqueResult<uint?>(api))
            .Throws<NotSupportedException>();

        await Assert
            .That(async () => await entity.List<Order>(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("AddEntity<Order>()");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(2);
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    /// <summary>
    /// A token cancelled at the call returns a cancelled task before the query takes its command,
    /// so nothing is sent or disposed and the query can still run with another token.
    /// </summary>
    [Test]
    public async Task ACancelledTokenSendsNothingAndLeavesTheQueryUsable()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();
        var query = session.CreateSQLQuery($"UPDATE t SET a = 1");

        await cancelled.CancelAsync();
        session.Add(SessionScenario.NewOrder(Id));

        var task = query.ExecuteUpdateAsync(cancelled.Token);

        await Assert.That(task.IsCanceled).IsTrue();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(0);
        await Assert.That(scenario.Database.Events).IsEqualTo("");

        await Assert.That(await query.ExecuteUpdateAsync()).IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    /// <summary>
    /// A failed write of the auto-flush rolls the implicit transaction back and keeps the change
    /// pending; the statement never runs and its command is disposed.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedAutoFlushSkipsTheStatementAndKeepsTheChangePending(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommand();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"UPDATE t SET a = 1").ExecuteUpdate(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(2);

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted.Single().Sql).IsEqualTo(InsertOrder);
    }

    /// <summary>
    /// A commit of the implicit transaction that fails has an unknown outcome, as after a flush, so
    /// the session is discarded.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedCommitOfTheImplicitTransactionDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommit();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"UPDATE t SET a = 1").ExecuteUpdate(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected commit failure.");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit-failed");

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuccessfulStatementCommitsTheAutoFlushAndAcceptsTheWrites(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));

        _ = await session.CreateSQLQuery($"UPDATE t SET a = 1").ExecuteUpdate(api);
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");

        await Assert
            .That(string.Join(" ; ", scenario.Database.Persisted.Select(command => command.Sql)))
            .IsEqualTo($"{InsertOrder} ; UPDATE t SET a = 1");

        await Assert
            .That(scenario.Database.Commands.All(command => command.InTransaction))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultReadsTheRowOrRefusesNoRowForAValueType(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("count", 3L)]);
        scenario.Database.ReturnsNoRow(["count"]);
        scenario.Database.ReturnsNoRow(["count"]);

        var count = await session.CreateSQLQuery($"SELECT count(*)").UniqueResult<long>(api);
        var none = await session.CreateSQLQuery($"SELECT 1 WHERE false").UniqueResult<long?>(api);

        await Assert.That(count).IsEqualTo(3L);
        await Assert.That(none).IsNull();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1 WHERE false").UniqueResult<long>(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(
                "UniqueResult<System.Int64>() found no row, which the non-nullable System.Int64 cannot represent. Read it as System.Int64? to get null."
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultReadsAValueObjectThroughItsConverter(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("id", Id)]);
        scenario.Database.ReturnsRow([("id", null)]);

        var id = await session.CreateSQLQuery($"SELECT id").UniqueResult<OrderId>(api);
        var missing = await session.CreateSQLQuery($"SELECT id").UniqueResult<OrderId?>(api);

        await Assert.That(id).IsEqualTo(OrderId.From(Id));
        await Assert.That(missing).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AResultOfTwoColumnsIsRejectedBeforeTheFirstRow(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("a", 1), ("b", 2)]);

        await Assert
            .That(async () => await session.CreateSQLQuery($"SELECT a, b").UniqueResult<int>(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("2 columns (a, b)");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }
}
