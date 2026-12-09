using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0018, Decision 5: a failure Torpor cannot vouch for discards a supplied session and the
/// application rolls back; Torpor never rolls back, and never writes in autocommit once the
/// application's transaction or connection ended.
/// </summary>
public sealed class SuppliedSessionFailureTests
{
    private const string Discarded = "must be discarded";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid OtherId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushThatFailsAtTheDriverDiscardsTheSessionWithoutARollback(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _, transaction) = Open(scenario);

        await using var disposable = session;

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommand();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        await AssertDiscarded(session, api);
        await Assert.That(transaction.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleVersionedUpdateDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _, _) = Open(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AConverterThatThrowsWhileAFlushBindsDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        var (session, _, _) = Open(scenario);

        await using var disposable = session;

        session.Add(SessionScenario.NewOrder(Id));
        HookedOrderPersistence.DuringBindInsert = () =>
            throw new InvalidOperationException("Injected converter failure.");

        try
        {
            await Assert
                .That(async () => await session.Flush(api))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("Injected converter failure.");
        }
        finally
        {
            HookedOrderPersistence.DuringBindInsert = null;
        }

        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadWhoseDriverCallFailsDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _, transaction) = Open(scenario);

        await using var disposable = session;

        scenario.Database.FailsCommand();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        await AssertDiscarded(session, api);
        await Assert.That(transaction.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeStatementWhoseDriverCallFailsDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _, transaction) = Open(scenario);

        await using var disposable = session;

        scenario.Database.FailsCommand();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"UPDATE orders SET notes = NULL").ExecuteUpdate(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        await AssertDiscarded(session, api);
        await Assert.That(transaction.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AClientSideFailureOfAReadLeavesTheSessionUsable(SessionApi api)
    {
        var scenario = new SessionScenario(binder: new FailingBinder());
        var (session, _, _) = Open(scenario);

        await using var disposable = session;

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected bind failure.");

        // Not discarded: the same usage error again, not the refusal.
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected bind failure.");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterTheApplicationEndedItsTransactionAReadMissFailsAndRunsNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, _, transaction) = Open(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        transaction.Commit();

        var commands = scenario.Database.Commands.Count;

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(OtherId)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Transaction is already completed");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(commands);

        // Not discarded: identity-map hits still work.
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(loaded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterTheApplicationEndedItsTransactionAFlushFailsDiscardsAndWritesNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, _, transaction) = Open(scenario);

        await using var disposable = session;

        transaction.Rollback();
        session.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Transaction is already completed");

        await AssertDiscarded(session, api);
        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.Persisted).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterTheApplicationClosedItsConnectionAReadFailsWithoutDiscardingAndAFlushDiscards(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (reading, connection, _) = Open(scenario);
        var (writing, _, _) = Open(scenario, connection);

        await using var readingDisposable = reading;
        await using var writingDisposable = writing;

        var opens = connection.Opens;

        connection.Close();

        await Assert
            .That(async () => await reading.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no longer open");

        // Not discarded: the same refusal again.
        await Assert
            .That(async () => await reading.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no longer open");

        writing.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(async () => await writing.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no longer open");

        await AssertDiscarded(writing, api);
        await Assert.That(connection.Opens).IsEqualTo(opens);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    private static async Task AssertDiscarded(ISession session, SessionApi api)
    {
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);

        await Assert
            .That(session.IsDirty)
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Discarded);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(OtherId)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Discarded);
    }

    private static (ISession Session, FakeConnection Connection, FakeTransaction Transaction) Open(
        SessionScenario scenario,
        FakeConnection? sharing = null
    )
    {
        var (connection, transaction) = SuppliedSessionOpeningTests.Application(
            scenario.Database,
            sharing
        );

        var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        return (session, connection, transaction);
    }
}
