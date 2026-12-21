using System;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Transactions;

/// <summary>
/// What a <see cref="SessionTransaction"/> tells its owner about how it ended (ADR-0033, Decision
/// 3): an explicit rollback and a dispose without a commit are told apart from a failed commit or
/// rollback, which leave the outcome unknown.
/// </summary>
public sealed class TransactionOutcomeTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACommitReportsCommitted(bool asynchronous)
    {
        using var scene = new Scene();

        await scene.Commit(asynchronous);

        await Assert
            .That(scene.Owner.Outcomes)
            .IsEquivalentTo([TransactionOutcome.Committed], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedCommitReportsUnknown(bool asynchronous)
    {
        using var scene = new Scene();

        scene.Driver.FailsCommit = true;

        await Assert
            .That(async () => await scene.Commit(asynchronous))
            .Throws<InvalidOperationException>();

        await Assert
            .That(scene.Owner.Outcomes)
            .IsEquivalentTo([TransactionOutcome.Unknown], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnExplicitRollbackReportsRolledBack(bool asynchronous)
    {
        using var scene = new Scene();

        await scene.Rollback(asynchronous);

        await Assert
            .That(scene.Owner.Outcomes)
            .IsEquivalentTo([TransactionOutcome.RolledBack], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADisposeWithoutACommitReportsRolledBack(bool asynchronous)
    {
        using var scene = new Scene();

        await scene.DisposeTransaction(asynchronous);

        await Assert
            .That(scene.Owner.Outcomes)
            .IsEquivalentTo([TransactionOutcome.RolledBack], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedRollbackReportsUnknown(bool asynchronous)
    {
        using var scene = new Scene();

        scene.Driver.FailsRollback = true;

        await Assert
            .That(async () => await scene.Rollback(asynchronous))
            .Throws<InvalidOperationException>();

        await Assert
            .That(scene.Owner.Outcomes)
            .IsEquivalentTo([TransactionOutcome.Unknown], CollectionOrdering.Matching);
    }

    private sealed class Scene : IDisposable
    {
        private readonly SessionTransaction _transaction;

        public Scene()
        {
            Connection = new OwnedConnection(new ScriptedDataSource(Driver));
            Owner = new RecordingOwner(Connection);
            _transaction = new SessionTransaction(Owner, Connection, Connection.BeginTransaction());
        }

        public ScriptedDriver Driver { get; } = new();

        public RecordingOwner Owner { get; }

        private OwnedConnection Connection { get; }

        public ValueTask Commit(bool asynchronous)
        {
            if (!asynchronous)
            {
                _transaction.Commit();

                return ValueTask.CompletedTask;
            }

            return _transaction.CommitAsync();
        }

        public ValueTask Rollback(bool asynchronous)
        {
            if (!asynchronous)
            {
                _transaction.Rollback();

                return ValueTask.CompletedTask;
            }

            return _transaction.RollbackAsync();
        }

        public void Dispose()
        {
            _transaction.Dispose();
            Connection.Dispose();
        }

        public ValueTask DisposeTransaction(bool asynchronous)
        {
            if (!asynchronous)
            {
                _transaction.Dispose();

                return ValueTask.CompletedTask;
            }

            return _transaction.DisposeAsync();
        }
    }

    private sealed class RecordingOwner(SessionConnection connection) : ITransactionOwner
    {
        public System.Collections.Generic.List<TransactionOutcome> Outcomes { get; } = [];

        public void FlushBeforeCommit() { }

        public ValueTask FlushBeforeCommitAsync(
            System.Threading.CancellationToken cancellationToken
        ) => ValueTask.CompletedTask;

        public void TransactionEnded(SessionTransaction transaction, TransactionOutcome outcome)
        {
            connection.Detach(transaction.Transaction);
            Outcomes.Add(outcome);
        }
    }
}
