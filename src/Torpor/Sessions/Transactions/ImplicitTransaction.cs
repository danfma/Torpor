using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The transaction a flush opens around its commands when the user has none, so the flush is
/// all-or-nothing. One instance per session, reused by every flush: it begins before the first
/// write of a flush that has two or more. A flush with a single write runs it in autocommit, where
/// the statement is atomic on its own, and a flush that writes nothing begins nothing.
/// </summary>
/// <remarks>
/// A failed commit, a failed rollback, or a sent autocommit statement that failed leaves the
/// database state unknown, unless the server reported an error and the connection is still open,
/// so it calls the discard callback: the session must not be retried against snapshots the
/// database may not hold.
/// </remarks>
internal sealed class ImplicitTransaction
{
    private const int MaxInnerExceptionDepth = 32;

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

    /// <summary>
    /// Settles the failure of a flush's only statement. A statement never sent applied nothing.
    /// Inside the user's transaction there is nothing to settle here: the session makes that
    /// transaction rollback-only. In autocommit, a sent statement is known not to have applied only
    /// when the server reported an error for it (a <see cref="DbException"/> with a
    /// <see cref="DbException.SqlState"/>, possibly wrapped, as a server-side cancellation is) and the
    /// connection is still open. Any other failure (a lost connection, a client-side timeout or
    /// cancellation, an I/O error) may hide a statement that committed, so the outcome is unknown
    /// and the session is discarded, as after a failed commit.
    /// </summary>
    /// <param name="failure">The exception the statement threw.</param>
    /// <param name="sent">Whether the failure happened after the statement was handed to the driver.</param>
    public void SettleFailedStatement(Exception failure, bool sent)
    {
        if (!sent || _connection.InTransaction || (_connection.IsOpen && IsServerError(failure)))
        {
            return;
        }

        _discardSession();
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

    /// <summary>
    /// Tells whether the failure, or an exception it wraps, is an error the server reported. Only the
    /// <see cref="Exception.InnerException"/> chain is walked: an <see cref="AggregateException"/>
    /// exposes its first inner exception there, so a server error among its later ones is not seen
    /// and the session is discarded, which is the conservative side. The walk stops after
    /// <see cref="MaxInnerExceptionDepth"/> steps, in case a pathological chain has a cycle.
    /// </summary>
    private static bool IsServerError(Exception failure)
    {
        var current = failure;
        var depth = 0;

        while (current is not DbException { SqlState: not null })
        {
            if (current.InnerException is not { } inner || ++depth == MaxInnerExceptionDepth)
            {
                return false;
            }

            current = inner;
        }

        return true;
    }
}
