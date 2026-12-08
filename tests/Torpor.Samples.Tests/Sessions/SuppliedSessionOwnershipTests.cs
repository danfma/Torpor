using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0018, Decision 3: Torpor never commits, rolls back, closes or disposes the connection and
/// the transaction the application supplied, in any outcome, and never begins a transaction there.
/// </summary>
public sealed class SuppliedSessionOwnershipTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task BeginTransactionIsRefusedBeforeAnyDriverCallAndTheSessionStaysUsable(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);

        await using var disposable = session;

        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("The session runs in the application's transaction");

        // Only the application's own open and begin: Torpor asked the driver for nothing.
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");
        await Assert.That(connection.Opens).IsEqualTo(1);

        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(transaction.Commits + transaction.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposeAfterASuccessfulFlushTouchesNeitherTheConnectionNorTheTransaction(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);

        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);
        await session.Close(api);

        AssertUntouched(connection, transaction);
        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposeAfterAFailedFlushTouchesNeitherTheConnectionNorTheTransaction(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommand();

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await session.Close(api);

        AssertUntouched(connection, transaction);
    }

    [Test]
    public async Task DisposeAfterACancelledFlushTouchesNeitherTheConnectionNorTheTransaction()
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);
        using var cancelled = new CancellationTokenSource();

        session.Add(SessionScenario.NewOrder(Id));
        await cancelled.CancelAsync();

        await Assert
            .That(async () => await session.FlushAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await session.DisposeAsync();

        AssertUntouched(connection, transaction);
    }

    [Test]
    public async Task DisposeAfterACancellationDuringTheFlushTouchesNeitherTheConnectionNorTheTransaction()
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommand(
            failure: new OperationCanceledException("canceling statement")
        );

        await Assert
            .That(async () => await session.FlushAsync())
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await session.GetAsync<Order, OrderId>(OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await session.DisposeAsync();

        AssertUntouched(connection, transaction);
    }

    [Test]
    public async Task AnOwnedSessionRefusesASecondBeginBeforeItLooksAtTheCancellationToken()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();

        await using var first = await session.BeginTransactionAsync();

        await cancelled.CancelAsync();

        await Assert
            .That(async () => await session.BeginTransactionAsync(cancelled.Token))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is still active");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposeWithPendingChangesWritesNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, connection, transaction) = Open(scenario);

        session.Add(SessionScenario.NewOrder(Id));
        await session.Close(api);

        await Assert.That(scenario.Database.Commands).IsEmpty();
        AssertUntouched(connection, transaction);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposeWhileAFlushExecutesIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        var (session, _, _) = Open(scenario);
        var refusals = new List<Exception>();

        session.Add(SessionScenario.NewOrder(Id));
        HookedOrderPersistence.DuringBindInsert = () => Refused(refusals, session, api);

        try
        {
            await session.Flush(api);
        }
        finally
        {
            HookedOrderPersistence.DuringBindInsert = null;
        }

        await Assert.That(refusals).Count().IsEqualTo(1);
        await Assert.That(refusals[0]).IsTypeOf<InvalidOperationException>();
        await Assert.That(refusals[0].Message).Contains("still executing");
    }

    private static void Refused(List<Exception> refusals, ISession session, SessionApi api)
    {
        try
        {
            if (api == SessionApi.Sync)
            {
                session.Dispose();
            }
            else
            {
                session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        catch (Exception exception)
        {
            refusals.Add(exception);
        }
    }

    private static void AssertUntouched(FakeConnection connection, FakeTransaction transaction)
    {
        if (
            connection.Closes
                + connection.Disposals
                + transaction.Commits
                + transaction.Rollbacks
                + transaction.Disposals
            != 0
        )
        {
            throw new InvalidOperationException(
                $"Torpor touched what it did not create: closes {connection.Closes}, disposals {connection.Disposals}, commits {transaction.Commits}, rollbacks {transaction.Rollbacks}, transaction disposals {transaction.Disposals}."
            );
        }
    }

    private static (ISession Session, FakeConnection Connection, FakeTransaction Transaction) Open(
        SessionScenario scenario
    )
    {
        var (connection, transaction) = SuppliedSessionOpeningTests.Application(scenario.Database);

        var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        return (session, connection, transaction);
    }
}
