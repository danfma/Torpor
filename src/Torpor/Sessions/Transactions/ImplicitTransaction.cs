using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The transaction a flush opens around its writes when the user has none, so the flush is
/// all-or-nothing. One instance per session, reused by every flush: the executions that need it
/// (<see cref="Writes.StatementsInTransaction"/>, <see cref="Writes.BatchInTransaction"/>) begin it
/// before their first write. A single statement in autocommit, an atomic batch and a flush that
/// writes nothing begin nothing; a failure of the first two is settled by
/// <see cref="Writes.AutocommitOutcome"/>.
/// </summary>
/// <remarks>
/// A failed commit or a failed rollback leaves the database state unknown, so it calls the discard
/// callback: the session must not be retried against snapshots the database may not hold.
/// </remarks>
internal sealed class ImplicitTransaction
{
    private readonly SessionConnection _connection;
    private readonly Action _discardSession;

    private DbTransaction? _transaction;

    public ImplicitTransaction(SessionConnection connection, Action discardSession)
    {
        _connection = connection;
        _discardSession = discardSession;
    }

    /// <summary>Begins the transaction before a write, unless one (implicit or explicit) is active.</summary>
    public void EnsureStarted()
    {
        if (!_connection.InTransaction)
        {
            _transaction = _connection.BeginTransaction();
        }
    }

    /// <summary>Begins the transaction before a write, asynchronously, unless one is active.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when a transaction is active.</returns>
    public async ValueTask EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (!_connection.InTransaction)
        {
            _transaction = await _connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Commits the transaction, if this flush began one. A failed commit discards the session.</summary>
    public void Commit()
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        try
        {
            transaction.Commit();
        }
        catch
        {
            _discardSession();

            throw;
        }
        finally
        {
            End(transaction);
        }
    }

    /// <summary>Commits the transaction asynchronously, if this flush began one.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    public async ValueTask CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        try
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _discardSession();

            throw;
        }
        finally
        {
            await EndAsync(transaction).ConfigureAwait(false);
        }
    }

    /// <summary>Rolls the transaction back, if this flush began one, without ever throwing.</summary>
    public void TryRollback()
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        try
        {
            transaction.Rollback();
        }
        catch
        {
            // Swallowed on purpose: the caller rethrows the failure that caused the rollback, which
            // is the one to report. The database state is now unknown, so the session is discarded.
            _discardSession();
        }
        finally
        {
            End(transaction);
        }
    }

    /// <summary>Rolls the transaction back asynchronously, if this flush began one, without ever throwing.</summary>
    /// <returns>A task that completes when the transaction is rolled back.</returns>
    public async ValueTask TryRollbackAsync()
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        try
        {
            // Not cancellable: an abandoned rollback would leave the transaction open.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // See TryRollback: keep the original failure, discard the session.
            _discardSession();
        }
        finally
        {
            await EndAsync(transaction).ConfigureAwait(false);
        }
    }

    private void End(DbTransaction transaction)
    {
        _transaction = null;
        _connection.Detach(transaction);

        try
        {
            transaction.Dispose();
        }
        catch
        {
            // Best-effort: the commit or rollback outcome is already decided, and a failed dispose
            // must neither mask it nor skip accepting the written entries. The connection itself
            // is released when the session is disposed.
        }
    }

    private async ValueTask EndAsync(DbTransaction transaction)
    {
        _transaction = null;
        _connection.Detach(transaction);

        try
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // See End: disposing is best-effort once the outcome is decided.
        }
    }
}
