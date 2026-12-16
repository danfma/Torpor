using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// What a stateless session refuses or allows around a statement and around the end of its
/// transaction (ADR-0033, Decisions 1 and 3): calls from inside a statement, a disposed or faulted
/// session, a session that writes and begins again after a rollback, and cancellation.
/// </summary>
public sealed class StatelessLifecycleTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryCallFromInsideAStatementAfterTheSendIsRefused(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        await using var transaction = await session.Begin(api);
        var refused = new List<string>();

        world.AfterSend = () =>
        {
            Refused(refused, "write", () => session.Insert(new Marker(9)));
            Refused(refused, "begin", () => session.BeginTransaction());
            Refused(refused, "dispose", session.Dispose);
            Refused(refused, "commit", transaction.Commit);
            Refused(refused, "rollback", transaction.Rollback);
        };

        await session.Insert(api, new Marker(1));

        await Assert
            .That(refused)
            .IsEquivalentTo(
                [
                    "write: still executing",
                    "begin: still executing",
                    "dispose: still executing",
                    "commit: still executing",
                    "rollback: still executing",
                ],
                CollectionOrdering.Matching
            );
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await transaction.Commit(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AsyncCallsFromInsideAStatementAfterTheSendAreRefusedToo(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        await using var transaction = await session.Begin(api);
        var refused = new List<string>();
        var faulted = new List<Task>();

        world.AfterSend = () =>
        {
            // A usage error of a write throws from the call; the others fault the task, as ISession's do.
            Refused(refused, "write", () => session.InsertAsync(new Marker(9)).AsTask());
            faulted.Add(session.BeginTransactionAsync().AsTask());
            faulted.Add(session.DisposeAsync().AsTask());
            faulted.Add(transaction.CommitAsync().AsTask());
        };

        await session.Insert(api, new Marker(1));

        await Assert
            .That(refused)
            .IsEquivalentTo(["write: still executing"], CollectionOrdering.Matching);

        foreach (var task in faulted)
        {
            await Assert
                .That(async () => await task)
                .Throws<InvalidOperationException>()
                .WithMessageContaining("still executing");
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingTheSessionRollsBackItsOpenTransactionAndDisposesItsConnection(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        var session = world.Open();

        await session.Begin(api);
        await session.Insert(api, new Marker(1));

        if (api == SessionApi.Sync)
        {
            session.Dispose();
        }
        else
        {
            await session.DisposeAsync();
        }

        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
        await Assert.That(async () => await session.Begin(api)).Throws<ObjectDisposedException>();

        // Disposing again is a no-op.
        session.Dispose();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFaultedSessionRefusesToBeginATransaction(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await session.Insert(api, new Marker(1)))
            .Throws<TimeoutException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterAnExplicitRollbackTheSameSessionWritesAndBeginsAnotherTransaction(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var first = await session.Begin(api);

        await session.Insert(api, new Marker(1));
        await first.Rollback(api);

        await session.Insert(api, new Marker(2));

        var second = await session.Begin(api);

        await session.Insert(api, new Marker(3));
        await second.Commit(api);

        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACancelledTokenSendsAndFillsNothingInsideOrOutsideATransaction(
        bool inTransaction
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        using var cancelled = new CancellationTokenSource();
        var basket = TenantBasket.Create(1);

        ISessionTransaction? transaction = null;

        if (inTransaction)
        {
            transaction = await session.BeginTransactionAsync();
        }

        var events = world.Driver.Events;

        await cancelled.CancelAsync();

        var write = session.UpdateAsync(basket, cancelled.Token);

        await Assert.That(write.IsCanceled).IsTrue();
        await Assert.That(basket.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(world.Driver.Events).IsEqualTo(events);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        if (transaction is not null)
        {
            await transaction.CommitAsync();
        }
    }

    [Test]
    public async Task BeginningATransactionWithACancelledTokenSendsNothingAndLeavesTheSessionOpen()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        using var cancelled = new CancellationTokenSource();

        // A driver that ignores the token would begin: the session itself must stop before asking.
        world.Driver.IgnoresCancellation = true;

        await cancelled.CancelAsync();

        await Assert
            .That(async () => await session.BeginTransactionAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        world.Driver.IgnoresCancellation = false;

        var transaction = await session.BeginTransactionAsync();

        await transaction.CommitAsync();
    }

    [Test]
    public async Task ACancellationAfterTheSendOutsideATransactionLeavesTheOutcomeUnknown()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        world.Driver.ExecuteFailure = () => new OperationCanceledException();

        await Assert
            .That(async () => await session.InsertAsync(new Marker(1)))
            .Throws<OperationCanceledException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    private static void Refused(List<string> refused, string call, Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException failure)
        {
            refused.Add(
                $"{call}: {(failure.Message.Contains("still executing") ? "still executing" : failure.Message)}"
            );
        }
    }
}
