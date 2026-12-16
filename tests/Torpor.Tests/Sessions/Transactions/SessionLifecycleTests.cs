using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Transactions;

/// <summary>
/// The transaction lifecycle a session shares with the stateless session (ADR-0006, ADR-0018): when a
/// transaction may begin, what ending one does to the session, and disposing once.
/// </summary>
public sealed class SessionLifecycleTests
{
    [Test]
    public async Task ATransactionBeginsAndIsTheUsersUntilItEnds()
    {
        using var scene = new Scene();

        var transaction = scene.Lifecycle.Begin(scene.Owner, scene.Connection);

        await Assert.That(scene.Lifecycle.Current).IsSameReferenceAs(transaction);

        scene.Lifecycle.Ended(scene.Connection, transaction, discardsSession: false);

        await Assert.That(scene.Lifecycle.Current).IsNull();
        await Assert.That(scene.Lifecycle.IsDiscarded).IsFalse();
    }

    [Test]
    public async Task AnotherTransactionIsRefusedWhileOneIsActiveAndWhileAStatementExecutes()
    {
        using var scene = new Scene();

        scene.Lifecycle.Begin(scene.Owner, scene.Connection);

        await Assert
            .That(() => scene.Lifecycle.Begin(scene.Owner, scene.Connection))
            .Throws<InvalidOperationException>();

        using var other = new Scene();

        other.Connection.Guard.Enter();

        await Assert
            .That(() => other.Lifecycle.Begin(other.Owner, other.Connection))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("still executing");

        other.Connection.Guard.Exit();
    }

    [Test]
    public async Task ASuppliedTransactionRefusesToBeginAnotherAndFailedInsideDiscardsTheSession()
    {
        var discarded = false;
        var supplied = new SuppliedTransaction(() => discarded = true);
        using var scene = new Scene(supplied);

        await Assert
            .That(() => scene.Lifecycle.Begin(scene.Owner, scene.Connection))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("application's transaction");

        scene.Lifecycle.FailedInside();

        await Assert.That(discarded).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task EndingATransactionDiscardsTheSessionOnlyWhenThePolicyDoes(bool discards)
    {
        using var scene = new Scene();
        var transaction = scene.Lifecycle.Begin(scene.Owner, scene.Connection);

        scene.Lifecycle.Ended(scene.Connection, transaction, discards);

        await Assert.That(scene.Lifecycle.IsDiscarded).IsEqualTo(discards);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DisposingEndsTheActiveTransactionAndTheConnectionOnceAndIsRefusedWhileAStatementExecutes(
        bool asynchronous
    )
    {
        var scene = new Scene();

        scene.Lifecycle.Begin(scene.Owner, scene.Connection);
        scene.Connection.Guard.Enter();

        await Assert
            .That(async () => await scene.Dispose(asynchronous))
            .Throws<InvalidOperationException>();
        await Assert.That(scene.Lifecycle.IsDisposed).IsFalse();

        scene.Connection.Guard.Exit();
        await scene.Dispose(asynchronous);

        await Assert.That(scene.Lifecycle.IsDisposed).IsTrue();
        await Assert.That(scene.Driver.Rollbacks).IsEqualTo(1);
        await Assert
            .That(() => scene.Lifecycle.ThrowIfDisposed(this))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TheStateFollowsDiscardAndDisposeAndDisposingTwiceDoesNothingMore(
        bool asynchronous
    )
    {
        var scene = new Scene();

        scene.Lifecycle.Begin(scene.Owner, scene.Connection);

        await Assert.That(scene.Lifecycle.State).IsEqualTo(SessionState.Open);

        scene.Lifecycle.Discard();

        await Assert.That(scene.Lifecycle.State).IsEqualTo(SessionState.Faulted);

        await scene.Dispose(asynchronous);

        // Disposed already, so even the refusal while a statement executes does not apply.
        scene.Connection.Guard.Enter();

        await scene.Dispose(asynchronous);

        scene.Connection.Guard.Exit();

        await Assert.That(scene.Lifecycle.State).IsEqualTo(SessionState.Closed);
        await Assert.That(scene.Driver.Rollbacks).IsEqualTo(1);
    }

    private sealed class Scene : IDisposable
    {
        public Scene(IUserTransaction? initial = null)
        {
            Connection = new OwnedConnection(new ScriptedDataSource(Driver));
            Lifecycle = new SessionLifecycle(initial);
            Owner = new DetachingOwner(Connection, this);
        }

        public ScriptedDriver Driver { get; } = new();

        public OwnedConnection Connection { get; }

        public SessionLifecycle Lifecycle;

        public DetachingOwner Owner { get; }

        public ValueTask Dispose(bool asynchronous)
        {
            if (!asynchronous)
            {
                Lifecycle.Dispose(Connection);

                return ValueTask.CompletedTask;
            }

            return Lifecycle.DisposeAsync(Connection);
        }

        public void Dispose() => Connection.Dispose();
    }

    private sealed class DetachingOwner(SessionConnection connection, Scene scene)
        : ITransactionOwner
    {
        public void FlushBeforeCommit() { }

        public ValueTask FlushBeforeCommitAsync(
            System.Threading.CancellationToken cancellationToken
        ) => ValueTask.CompletedTask;

        public void TransactionEnded(SessionTransaction transaction, TransactionOutcome outcome) =>
            scene.Lifecycle.Ended(connection, transaction, discardsSession: false);
    }
}
