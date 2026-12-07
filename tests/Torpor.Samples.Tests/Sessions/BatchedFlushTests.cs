using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A flush of several writes over a fake driver that can batch: one atomic batch with no
/// transaction, a batch in a transaction, or one command per write when the provider does not
/// batch. <see cref="SessionTests"/> covers the same flushes over a driver that cannot batch.
/// </summary>
public sealed class BatchedFlushTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SeveralWritesGoInOneAtomicBatchWithNoTransaction(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(new Label(Guid.NewGuid()));
        session.Add(SessionScenario.NewOrder(SecondId));
        await session.Flush(api);
        await session.Flush(api);

        var commands = scenario.Database.Commands;

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(commands).Count().IsEqualTo(3);

        await Assert
            .That(commands.All(command => command is { InBatch: true, InTransaction: false }))
            .IsTrue();

        // The orders reference a customer, so their type ranks above the label's: the label, then both orders.
        await Assert.That(commands[0].Sql).StartsWith("INSERT INTO \"labels\"");
        await Assert.That(commands[1].ParameterText).StartsWith($"Guid:{Id} ");
        await Assert.That(commands[2].ParameterText).StartsWith($"Guid:{SecondId} ");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASingleWriteStaysOneCommandInAutocommitWhenTheDriverBatches(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Batches).IsEqualTo(0);
        await Assert.That(scenario.Database.Commands[0].InBatch).IsFalse();
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AServerErrorInAnAtomicBatchAppliesNothingAndARetryWritesEverythingOnce(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));

        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("duplicate key", "23505")
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("duplicate key");

        // The server rejected the second statement, so the batch applied nothing and nothing needs
        // rolling back: there was no transaction to begin with.
        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Persisted).IsEmpty();

        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Batches).IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted[0].ParameterText).StartsWith($"Guid:{Id} ");

        await Assert
            .That(scenario.Database.Persisted[1].ParameterText)
            .StartsWith($"Guid:{SecondId} ");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAtomicBatchWhoseConnectionFailsToOpenKeepsEveryWritePending(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));
        scenario.Database.FailsOpen();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected open failure");

        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open-failed,open");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AClientSideFailureOfAnAtomicBatchDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        // No SQLSTATE: the server reported nothing, so the batch may have committed.
        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));

        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("stream read failed", null)
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("stream read failed");

        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AServerErrorOnABrokenConnectionInAnAtomicBatchDiscardsTheSession(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));

        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("terminating connection", "57P01"),
            breaksConnection: true
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("terminating connection");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,broken");
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAtomicBatchJoinsTheExplicitTransactionAndAFailureMakesItRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));
        await session.Flush(api);

        await Assert.That(scenario.Database.Batches).IsEqualTo(1);

        await Assert
            .That(scenario.Database.Commands.All(command => command.InTransaction))
            .IsTrue();

        // A server error does not matter inside the user's transaction: it becomes rollback-only.
        session.Add(new Label(Guid.NewGuid()));
        session.Add(new Label(Guid.NewGuid()));

        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("duplicate key", "23505")
        );

        await Assert.That(async () => await session.Flush(api)).Throws<FakeDbException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");

        await transaction.Rollback(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.Persisted).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchNotDeclaredAtomicRunsInTheImplicitTransaction(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.InTransaction);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(new Label(Guid.NewGuid()));
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);

        await Assert
            .That(
                scenario.Database.Commands.All(command =>
                    command is { InBatch: true, InTransaction: true }
                )
            )
            .IsTrue();

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedBatchInTheImplicitTransactionRollsBackAndARetryWritesEverythingOnce(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.InTransaction);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));

        // Not a server error, yet the session stays usable: the transaction makes the outcome
        // known.
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.Persisted).IsEmpty();

        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,begin,commit");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AProviderThatDoesNotBatchSendsOneCommandPerWriteEvenWhenTheDriverCan(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.None);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(new Label(Guid.NewGuid()));
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Batches).IsEqualTo(0);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands.All(command => !command.InBatch)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheProvidersFailureClassifierDecidesWhatTheServerRejected(SessionApi api)
    {
        var scenario = new SessionScenario(
            batching: WriteBatching.Atomic,
            classifier: new InvalidOperationIsServerError()
        );

        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(SecondId));

        // The default classifier would discard the session for this failure; this one says the
        // server rejected it, so the writes stay pending.
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    private static async Task AssertDiscarded(ISession session, SessionApi api)
    {
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    /// <summary>
    /// A classifier for a driver whose server errors surface as
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    private sealed class InvalidOperationIsServerError : IFailureClassifier
    {
        public bool IsServerError(Exception failure) => failure is InvalidOperationException;
    }
}
