using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// An explicit transaction of a session. Commit flushes the session first. Disposing it without a
/// commit rolls it back explicitly, so the behaviour does not depend on the driver. A flush, or a
/// driver call of a statement (<see cref="UserTransactionOnFailure"/>), that fails inside it makes it
/// rollback-only. It reaches its session only through <see cref="ITransactionOwner"/>.
/// </summary>
internal sealed class SessionTransaction : ISessionTransaction, IUserTransaction
{
    private readonly ITransactionOwner _owner;
    private readonly SessionConnection _connection;

    private bool _completed;
    private bool _disposed;
    private bool _rollbackOnly;

    /// <summary>Wraps a driver transaction the owner began.</summary>
    /// <param name="owner">The session, for the flush before a commit and the end of the transaction.</param>
    /// <param name="connection">
    /// The session's connection, whose <see cref="OpenReaderGuard"/> refuses a commit or a rollback
    /// while a statement is executing (ADR-0006, Decision 11).
    /// </param>
    /// <param name="transaction">The driver transaction.</param>
    public SessionTransaction(
        ITransactionOwner owner,
        SessionConnection connection,
        DbTransaction transaction
    )
    {
        _owner = owner;
        _connection = connection;
        Transaction = transaction;
    }

    /// <summary>Gets the driver's transaction, which the session's commands join.</summary>
    public DbTransaction Transaction { get; }

    /// <summary>
    /// Forbids any commit, after a flush or a driver call of a statement failed inside the
    /// transaction.
    /// </summary>
    public void FailedInside() => _rollbackOnly = true;

    public void RefuseBegin() => throw SessionConnection.TransactionStillActive();

    public void Commit()
    {
        ThrowIfNotCommittable();
        _connection.Guard.ThrowIfReading();
        _owner.FlushBeforeCommit();

        try
        {
            Transaction.Commit();
        }
        catch
        {
            // The outcome of a failed commit is unknown, so the owner is told so: it discards the
            // session instead of trusting snapshots the database may not hold.
            End(TransactionOutcome.Unknown);

            throw;
        }

        End(TransactionOutcome.Committed);
    }

    public async ValueTask CommitAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfNotCommittable();
        _connection.Guard.ThrowIfReading();

        // Before any I/O, whatever the flush mode does: a token cancelled at the call must not
        // reach the driver's commit, whose failure ends the transaction with an unknown outcome.
        cancellationToken.ThrowIfCancellationRequested();
        await _owner.FlushBeforeCommitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await Transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // See Commit: an unknown outcome discards the session.
            End(TransactionOutcome.Unknown);

            throw;
        }

        End(TransactionOutcome.Committed);
    }

    public void Rollback()
    {
        ThrowIfCompleted();
        _connection.Guard.ThrowIfReading();
        RollbackCore();
    }

    /// <remarks>
    /// The token is deliberately not passed to the rollback: a cancelled rollback would leave the
    /// transaction open with an unknown outcome, which is worse than waiting for it to finish.
    /// </remarks>
    public async ValueTask RollbackAsync(CancellationToken cancellationToken = default)
    {
        // Intentionally unused: see the remarks. The parameter exists for the interface's shape.
        _ = cancellationToken;

        ThrowIfCompleted();
        _connection.Guard.ThrowIfReading();
        await RollbackCoreAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ThrowIfReadingWhileActive();
        _disposed = true;

        if (!_completed)
        {
            try
            {
                RollbackCore();
            }
            catch
            {
                DisposeDriverTransaction();

                throw;
            }
        }

        DisposeDriverTransaction();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        ThrowIfReadingWhileActive();
        _disposed = true;

        if (!_completed)
        {
            try
            {
                await RollbackCoreAsync().ConfigureAwait(false);
            }
            catch
            {
                await DisposeDriverTransactionAsync().ConfigureAwait(false);

                throw;
            }
        }

        await DisposeDriverTransactionAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Refuses to roll back an active transaction while a statement of the session executes
    /// (ADR-0006, Decision 11): the dispose would end the running call's transaction under it. A
    /// completed transaction's dispose touches no connection, so it stays allowed.
    /// </summary>
    private void ThrowIfReadingWhileActive()
    {
        if (!_completed)
        {
            _connection.Guard.ThrowIfReading();
        }
    }

    private void DisposeDriverTransaction()
    {
        try
        {
            Transaction.Dispose();
        }
        catch
        {
            // Best-effort: by now the outcome is decided (committed, rolled back, or a rollback
            // exception is about to propagate). A failed dispose must neither replace that
            // exception nor make a completed commit look failed, which would invite a retry that
            // duplicates rows. The connection is released when the session is disposed.
        }
    }

    private async ValueTask DisposeDriverTransactionAsync()
    {
        try
        {
            await Transaction.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // See DisposeDriverTransaction.
        }
    }

    private void RollbackCore()
    {
        try
        {
            Transaction.Rollback();
        }
        catch
        {
            End(TransactionOutcome.Unknown);

            throw;
        }

        End(TransactionOutcome.RolledBack);
    }

    private async ValueTask RollbackCoreAsync()
    {
        try
        {
            await Transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            End(TransactionOutcome.Unknown);

            throw;
        }

        End(TransactionOutcome.RolledBack);
    }

    private void End(TransactionOutcome outcome)
    {
        _completed = true;
        _owner.TransactionEnded(this, outcome);
    }

    private void ThrowIfNotCommittable()
    {
        ThrowIfCompleted();

        if (_rollbackOnly)
        {
            throw new InvalidOperationException(
                "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it."
            );
        }
    }

    private void ThrowIfCompleted()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_completed)
        {
            throw new InvalidOperationException("The transaction has already completed.");
        }
    }
}
