using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// The session. Every operation runs a CPU-only core on the entity's tracker (find, prepare,
/// hydrate, accept) and differs between its sync and async flavours only in how the command is
/// executed. Not thread-safe; see <see cref="ISession"/>.
/// </summary>
internal sealed class Session : ISession, ITransactionOwner, IWriteTarget
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly EntityTrackers _trackers;

    private SessionTransaction? _transaction;
    private bool _disposed;
    private bool _discarded;

    public Session(
        DatabaseProvider provider,
        CompiledCatalog catalog,
        WriteExecutionFactory writeExecutions
    )
    {
        var discard = Discard;

        _writeExecutions = writeExecutions;
        _binder = provider.Binder;
        _connection = new SessionConnection(provider.DataSource);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
        _trackers = new EntityTrackers(catalog);
    }

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = _trackers.For<TEntity, TId>();

        return tracker.TryFind(id, out var tracked) ? tracked : Load(tracker, id);
    }

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = _trackers.For<TEntity, TId>();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (tracker.TryFind(id, out var tracked))
        {
            return new ValueTask<TEntity?>(tracked);
        }

        return LoadAsync(tracker, id, cancellationToken);
    }

    public void Add<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        _trackers.For<TEntity>().Add(entity);
    }

    public void Flush()
    {
        ThrowIfUnusable();
        WriteAll();
        _implicitTransaction.Commit();
        _trackers.AcceptWrites();
    }

    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfUnusable();
        cancellationToken.ThrowIfCancellationRequested();
        await WriteAllAsync(cancellationToken).ConfigureAwait(false);
        await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        _trackers.AcceptWrites();
    }

    public ISessionTransaction BeginTransaction()
    {
        ThrowIfUnusable();

        _transaction = new SessionTransaction(this, _connection.BeginTransaction());

        return _transaction;
    }

    public async ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnusable();
        cancellationToken.ThrowIfCancellationRequested();

        var transaction = await _connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        _transaction = new SessionTransaction(this, transaction);

        return _transaction;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _transaction?.Dispose();
        }
        finally
        {
            _connection.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_transaction is { } transaction)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    void ITransactionOwner.FlushBeforeCommit() => Flush();

    ValueTask ITransactionOwner.FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
        FlushAsync(cancellationToken);

    void ITransactionOwner.TransactionEnded(SessionTransaction transaction, bool committed)
    {
        _connection.Detach(transaction.Transaction);

        if (ReferenceEquals(_transaction, transaction))
        {
            _transaction = null;
        }

        if (!committed)
        {
            Discard();
        }
    }

    /// <summary>
    /// Loads one row by identifier. An exception that escapes a driver I/O call (executing the
    /// reader, reading the row, closing the reader), whatever its type, makes the user's
    /// transaction rollback-only (ADR-0006, Decision 10): the database may have aborted it already.
    /// Preparing the command and hydrating the row (a converter, a typed getter) are client-side,
    /// so their failures leave it committable.
    /// </summary>
    /// <remarks>
    /// The boundary is a try/catch around each driver call, not a wrapper, so the async flavour
    /// awaits the driver's tasks directly and adds no state machine. The reader is declared before
    /// its try so that only the driver call sits inside it; it is assigned once. Reading and
    /// closing use <see cref="DriverCallFailed"/> as an exception filter, which also works inside
    /// the <c>finally</c>, where a rethrow is not allowed (CA2219).
    /// </remarks>
    private TEntity? Load<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        using var command = _connection.CreateCommand();

        tracker.PrepareSelectById(id, command, _binder);
        _connection.OpenFor(command);

        DbDataReader reader;

        try
        {
            reader = command.ExecuteReader(CommandBehavior.SingleRow);
        }
        catch
        {
            DriverCallFailed();

            throw;
        }

        try
        {
            try
            {
                if (!reader.Read())
                {
                    return null;
                }
            }
            catch when (DriverCallFailed())
            {
                // Never entered: the filter marks the transaction and declines the exception.
            }

            return tracker.Load(reader, id);
        }
        finally
        {
            try
            {
                reader.Dispose();
            }
            catch when (DriverCallFailed())
            {
                // Never entered: the filter marks the transaction and declines the exception.
            }
        }
    }

    /// <summary>Loads one row by identifier, asynchronously; see <see cref="Load"/>.</summary>
    private async ValueTask<TEntity?> LoadAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var command = _connection.CreateCommand();

        await using (command.ConfigureAwait(false))
        {
            tracker.PrepareSelectById(id, command, _binder);
            await _connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);

            DbDataReader reader;

            try
            {
                reader = await command
                    .ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                DriverCallFailed();

                throw;
            }

            try
            {
                try
                {
                    if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        return null;
                    }
                }
                catch when (DriverCallFailed())
                {
                    // Never entered: the filter marks the transaction and declines the exception.
                }

                return tracker.Load(reader, id);
            }
            finally
            {
                try
                {
                    await reader.DisposeAsync().ConfigureAwait(false);
                }
                catch when (DriverCallFailed())
                {
                    // Never entered: the filter marks the transaction and declines the exception.
                }
            }
        }
    }

    /// <summary>
    /// Issues every pending write through the execution <see cref="WriteExecutionFactory"/> picks
    /// from the number of writes (the lookahead decides one or several before anything executes),
    /// the user's transaction and the provider's batching. On failure it reverts the writes, rolls
    /// the implicit transaction back if one began and rethrows the original exception.
    /// </summary>
    private void WriteAll()
    {
        var writes = _trackers.PendingWrites();

        try
        {
            var first = writes.Next();

            if (!first.Exists)
            {
                return;
            }

            var execution = _writeExecutions.For(writes.HasNext(), _transaction is not null);

            execution.Execute(this, ref writes, first);
        }
        catch
        {
            FailFlush();
            _implicitTransaction.TryRollback();

            throw;
        }
    }

    private async ValueTask WriteAllAsync(CancellationToken cancellationToken)
    {
        var writes = _trackers.PendingWrites();

        try
        {
            var first = writes.Next();

            if (!first.Exists)
            {
                return;
            }

            var execution = _writeExecutions.For(writes.HasNext(), _transaction is not null);

            await execution
                .ExecuteAsync(this, writes, first, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            FailFlush();
            await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>
    /// Returns every entry the flush wrote to pending and, inside the user's transaction, makes it
    /// rollback-only: some of its writes may have reached the database.
    /// </summary>
    private void FailFlush()
    {
        _trackers.RejectWrites();
        _transaction?.MarkRollbackOnly();
    }

    /// <summary>
    /// The exception filter of a driver call: makes the user's transaction rollback-only (outside
    /// one, does nothing) and declines the exception, so it propagates unchanged.
    /// </summary>
    /// <returns>Always <see langword="false"/>.</returns>
    private bool DriverCallFailed()
    {
        _transaction?.MarkRollbackOnly();

        return false;
    }

    private void Discard() => _discarded = true;

    private void ThrowIfUnusable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_discarded)
        {
            throw new InvalidOperationException(
                "The session must be discarded: after a rollback, or a commit or rollback that failed, its tracked entities may no longer match the database. Dispose it and open a new session."
            );
        }
    }
}
