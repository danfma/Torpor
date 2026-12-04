using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// How a flush with no transaction around it settles what goes wrong around the write itself: a
/// classifier that throws, a command or batch whose dispose throws, a cancellation before the write
/// is sent, a command or batch that cannot join its transaction. One write runs as a single
/// statement in autocommit; two run as one atomic batch.
/// </summary>
public sealed class AutocommitFailureTests
{
    private const int OneStatement = 1;
    private const int AtomicBatch = 2;

    [Test]
    [Arguments(SessionApi.Sync, OneStatement)]
    [Arguments(SessionApi.Async, OneStatement)]
    [Arguments(SessionApi.Sync, AtomicBatch)]
    [Arguments(SessionApi.Async, AtomicBatch)]
    public async Task AClassifierThatThrowsDiscardsTheSessionAndTheWriteFailurePropagates(
        SessionApi api,
        int writes
    )
    {
        var scenario = new SessionScenario(
            batching: WriteBatching.Atomic,
            classifier: new ThrowingClassifier()
        );

        await using var session = scenario.Factory.OpenSession();

        AddOrders(session, writes);

        scenario.Database.FailsCommand(
            successes: writes - 1,
            failure: new FakeDbException("duplicate key", "23505")
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("duplicate key");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync, OneStatement)]
    [Arguments(SessionApi.Async, OneStatement)]
    [Arguments(SessionApi.Sync, AtomicBatch)]
    [Arguments(SessionApi.Async, AtomicBatch)]
    public async Task ADisposeThatFailsAfterTheWriteAppliedDoesNotFailTheFlush(
        SessionApi api,
        int writes
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        AddOrders(session, writes);
        scenario.Database.FailsStatementDispose();

        await session.Flush(api);
        await session.Flush(api);

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(writes);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(writes);
    }

    [Test]
    [Arguments(SessionApi.Sync, OneStatement)]
    [Arguments(SessionApi.Async, OneStatement)]
    [Arguments(SessionApi.Sync, AtomicBatch)]
    [Arguments(SessionApi.Async, AtomicBatch)]
    public async Task ADisposeThatFailsAfterAServerErrorDoesNotReplaceIt(SessionApi api, int writes)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        AddOrders(session, writes);
        scenario.Database.FailsStatementDispose();

        scenario.Database.FailsCommand(
            successes: writes - 1,
            failure: new FakeDbException("duplicate key", "23505")
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("duplicate key");

        // The server rejected the write, so it stays pending and the retry applies it once.
        await session.Flush(api);

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(writes);
    }

    [Test]
    [Arguments(OneStatement)]
    [Arguments(AtomicBatch)]
    public async Task ACancellationBeforeTheWriteIsSentKeepsItPendingAndTheSessionUsable(int writes)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();

        AddOrders(session, writes);
        scenario.Database.CancelsOnOpen(cancellation);

        await Assert
            .That(async () => await session.FlushAsync(cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();

        await session.FlushAsync();

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(writes);
    }

    [Test]
    [Arguments(SessionApi.Sync, OneStatement)]
    [Arguments(SessionApi.Async, OneStatement)]
    [Arguments(SessionApi.Sync, AtomicBatch)]
    [Arguments(SessionApi.Async, AtomicBatch)]
    public async Task AStatementThatCannotJoinItsTransactionIsDisposedAndTheWriteStaysPending(
        SessionApi api,
        int writes
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        AddOrders(session, writes);
        scenario.Database.FailsEnlist();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected enlist failure");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(writes);
    }

    private static void AddOrders(ISession session, int count)
    {
        for (var index = 0; index < count; index++)
        {
            session.Add(SessionScenario.NewOrder(Guid.NewGuid()));
        }
    }

    private sealed class ThrowingClassifier : IFailureClassifier
    {
        public bool IsServerError(Exception failure) =>
            throw new InvalidOperationException("The classifier failed.");
    }
}
