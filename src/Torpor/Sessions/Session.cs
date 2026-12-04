using System;
using System.Collections.Generic;
using System.Data;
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
    private readonly CompiledCatalog _catalog;
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly EntityTracker?[] _trackersBySlot;
    private readonly List<EntityTracker> _trackersInCreationOrder = [];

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

        _catalog = catalog;
        _writeExecutions = writeExecutions;
        _binder = provider.Binder;
        _connection = new SessionConnection(provider.DataSource);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
        _trackersBySlot = new EntityTracker?[catalog.SlotCount];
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

        var tracker = TrackerFor<TEntity, TId>();

        if (tracker.TryFind(id, out var tracked))
        {
            return tracked;
        }

        using var command = _connection.CreateCommand();

        tracker.PrepareSelectById(id, command, _binder);

        using var reader = command.ExecuteReader(CommandBehavior.SingleRow);

        return reader.Read() ? tracker.Load(reader) : null;
    }

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = TrackerFor<TEntity, TId>();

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

        TrackerFor<TEntity>().Add(entity);
    }

    public void Flush()
    {
        ThrowIfUnusable();
        WriteAll();
        _implicitTransaction.Commit();
        AcceptWrites();
    }

    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfUnusable();
        cancellationToken.ThrowIfCancellationRequested();
        await WriteAllAsync(cancellationToken).ConfigureAwait(false);
        await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        AcceptWrites();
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

    private async ValueTask<TEntity?> LoadAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var command = await _connection.CreateCommandAsync(cancellationToken).ConfigureAwait(false);

        await using (command.ConfigureAwait(false))
        {
            tracker.PrepareSelectById(id, command, _binder);

            var reader = await command
                .ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
                .ConfigureAwait(false);

            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? tracker.Load(reader)
                    : null;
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
        var writes = new PendingWriteCursor(_trackersInCreationOrder);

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
        var writes = new PendingWriteCursor(_trackersInCreationOrder);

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
        foreach (var tracker in _trackersInCreationOrder)
        {
            tracker.RejectWrites();
        }

        _transaction?.MarkRollbackOnly();
    }

    private void AcceptWrites()
    {
        foreach (var tracker in _trackersInCreationOrder)
        {
            tracker.AcceptWrites();
        }
    }

    private EntityTracker<TEntity, TId> TrackerFor<TEntity, TId>()
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var index = EntitySlot<TEntity>.Index;
        var existing = (uint)index < (uint)_trackersBySlot.Length ? _trackersBySlot[index] : null;

        return existing switch
        {
            EntityTracker<TEntity, TId> tracker => tracker,
            null => Track(index, _catalog.CreateTracker<TEntity, TId>()),
            _ => throw _catalog.WrongIdentifier<TEntity, TId>(),
        };
    }

    private EntityTracker<TEntity> TrackerFor<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;
        var existing = (uint)index < (uint)_trackersBySlot.Length ? _trackersBySlot[index] : null;

        return existing as EntityTracker<TEntity>
            ?? Track(index, _catalog.CreateTracker<TEntity>());
    }

    /// <summary>Keeps a new tracker by slot, for lookup, and in creation order, for flush order.</summary>
    private T Track<T>(int index, T tracker)
        where T : EntityTracker
    {
        _trackersBySlot[index] = tracker;
        _trackersInCreationOrder.Add(tracker);

        return tracker;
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
