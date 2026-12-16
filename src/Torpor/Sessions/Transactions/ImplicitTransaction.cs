using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The transaction a flush, or a call of a stateless session, opens around its writes when the user
/// has none, so the flush or the call is all-or-nothing. One instance per session, reused by every
/// flush or call: the executions that need it (<see cref="Writes.StatementsInTransaction{TWrites}"/>,
/// <see cref="Writes.BatchInTransaction{TWrites}"/>) begin it before their first write. A single
/// statement in autocommit, an atomic batch and a flush that writes nothing begin nothing; a failure of
/// the first two is settled by <see cref="Writes.AutocommitOutcome"/>. A stateless call that began one
/// commits it itself, before it accepts what the database stored, and rolls it back when it fails.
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

    /// <summary>Gets whether this flush or call began a transaction that has not been committed or rolled back yet.</summary>
    public bool IsActive => _transaction is not null;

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

    /// <summary>Commits the transaction, if this flush or call began one. A failed commit discards the session.</summary>
    public void Commit()
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        CommitCore(transaction);
    }

    /// <summary>
    /// Commits the transaction a native statement's call began around itself (ADR-0006,
    /// Decision 9). Unlike <see cref="Commit"/>, a transaction that is gone is an error, never a
    /// no-op: the call's writes and its statement were meant to commit together, so a missing
    /// transaction means they did not, and the session is discarded.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active any more.</exception>
    public void CommitBegun()
    {
        if (_transaction is not { } transaction)
        {
            _discardSession();

            throw Gone();
        }

        CommitCore(transaction);
    }

    /// <summary>Commits the transaction a native statement's call began, asynchronously; see <see cref="CommitBegun"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    public ValueTask CommitBegunAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not { } transaction)
        {
            _discardSession();

            return ValueTask.FromException(Gone());
        }

        return CommitCoreAsync(transaction, cancellationToken);
    }

    private void CommitCore(DbTransaction transaction)
    {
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
    public ValueTask CommitAsync(CancellationToken cancellationToken) =>
        _transaction is { } transaction
            ? CommitCoreAsync(transaction, cancellationToken)
            : ValueTask.CompletedTask;

    private async ValueTask CommitCoreAsync(
        DbTransaction transaction,
        CancellationToken cancellationToken
    )
    {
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

    /// <summary>Rolls the transaction back, if this flush or call began one, without ever throwing.</summary>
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

    /// <summary>
    /// The error of a call whose transaction is gone before its commit; the caller discards the
    /// session first, as after a failed commit, because the outcome is unknown.
    /// </summary>
    private static InvalidOperationException Gone() =>
        new(
            "The transaction this call began around its writes and its statement is no longer active, so nothing was committed. The session must be discarded."
        );
}
