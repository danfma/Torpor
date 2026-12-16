using System;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Transactions;

/// <summary>
/// The transaction lifecycle a session shares with the stateless session (ADR-0006, ADR-0018): when a
/// transaction may begin, what ending one does to the session, and disposing once.
/// </summary>
public sealed class SessionTransactionsTests
{
    [Test]
    public async Task ATransactionBeginsAndIsTheUsersUntilItEnds()
    {
        using var scene = new Scene();

        var transaction = scene.Transactions.Begin(scene.Owner, scene.Connection);

        await Assert.That(scene.Transactions.Current).IsSameReferenceAs(transaction);

        scene.Transactions.Ended(scene.Connection, transaction, discardsSession: false);

        await Assert.That(scene.Transactions.Current).IsNull();
        await Assert.That(scene.Transactions.IsDiscarded).IsFalse();
    }

    [Test]
    public async Task AnotherTransactionIsRefusedWhileOneIsActiveAndWhileAStatementExecutes()
    {
        using var scene = new Scene();

        scene.Transactions.Begin(scene.Owner, scene.Connection);

        await Assert
            .That(() => scene.Transactions.Begin(scene.Owner, scene.Connection))
            .Throws<InvalidOperationException>();

        using var other = new Scene();

        other.Connection.Guard.Enter();

        await Assert
            .That(() => other.Transactions.Begin(other.Owner, other.Connection))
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
            .That(() => scene.Transactions.Begin(scene.Owner, scene.Connection))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("application's transaction");

        scene.Transactions.FailedInside();

        await Assert.That(discarded).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task EndingATransactionDiscardsTheSessionOnlyWhenThePolicyDoes(bool discards)
    {
        using var scene = new Scene();
        var transaction = scene.Transactions.Begin(scene.Owner, scene.Connection);

        scene.Transactions.Ended(scene.Connection, transaction, discards);

        await Assert.That(scene.Transactions.IsDiscarded).IsEqualTo(discards);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DisposingEndsTheActiveTransactionAndTheConnectionOnceAndIsRefusedWhileAStatementExecutes(
        bool asynchronous
    )
    {
        var scene = new Scene();

        scene.Transactions.Begin(scene.Owner, scene.Connection);
        scene.Connection.Guard.Enter();

        await Assert
            .That(async () => await scene.Dispose(asynchronous))
            .Throws<InvalidOperationException>();
        await Assert.That(scene.Transactions.IsDisposed).IsFalse();

        scene.Connection.Guard.Exit();
        await scene.Dispose(asynchronous);

        await Assert.That(scene.Transactions.IsDisposed).IsTrue();
        await Assert.That(scene.Driver.Rollbacks).IsEqualTo(1);
        await Assert
            .That(() => scene.Transactions.ThrowIfDisposed(this))
            .Throws<ObjectDisposedException>();
    }

    private sealed class Scene : IDisposable
    {
        public Scene(IUserTransaction? initial = null)
        {
            Connection = new OwnedConnection(new ScriptedDataSource(Driver));
            Transactions = new SessionTransactions(initial);
            Owner = new DetachingOwner(Connection, this);
        }

        public ScriptedDriver Driver { get; } = new();

        public OwnedConnection Connection { get; }

        public SessionTransactions Transactions;

        public DetachingOwner Owner { get; }

        public ValueTask Dispose(bool asynchronous)
        {
            if (!asynchronous)
            {
                Transactions.Dispose(Connection);

                return ValueTask.CompletedTask;
            }

            return Transactions.DisposeAsync(Connection);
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
            scene.Transactions.Ended(connection, transaction, discardsSession: false);
    }
}
