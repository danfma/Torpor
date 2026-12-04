using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// The session. Every operation runs a CPU-only core on the entity's tracker (find, prepare,
/// hydrate, accept) and differs between its sync and async flavours only in how the command is
/// executed. Not thread-safe; see <see cref="ISession"/>.
/// </summary>
internal sealed class Session : ISession, ITransactionOwner
{
    private readonly CompiledCatalog _catalog;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly EntityTracker?[] _trackersBySlot;
    private readonly List<EntityTracker> _trackersInCreationOrder = [];

    private SessionTransaction? _transaction;
    private bool _disposed;
    private bool _discarded;

    public Session(DatabaseProvider provider, CompiledCatalog catalog)
    {
        _catalog = catalog;
        _binder = provider.Binder;
        _connection = new SessionConnection(provider.DataSource);
        _implicitTransaction = new ImplicitTransaction(_connection, Discard);
        _trackersBySlot = new EntityTracker?[catalog.SlotCount];
    }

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
    /// Issues every pending write. When the user has no transaction, a single write runs in
    /// autocommit, where the statement is atomic on its own, and two or more run in the implicit
    /// transaction; the lookahead decides which before anything executes. On failure it reverts the
    /// writes, rolls the implicit transaction back and rethrows the original exception.
    /// </summary>
    private void WriteAll()
    {
        var writes = new PendingWriteCursor(_trackersInCreationOrder);

        try
        {
            var write = writes.Next();

            if (!write.Exists)
            {
                return;
            }

            if (!writes.HasNext())
            {
                ExecuteAlone(writes.Tracker, write);

                return;
            }

            _implicitTransaction.EnsureStarted();

            do
            {
                Execute(writes.Tracker, write);
                write = writes.Next();
            } while (write.Exists);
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
            var write = writes.Next();

            if (!write.Exists)
            {
                return;
            }

            if (!writes.HasNext())
            {
                await ExecuteAloneAsync(writes.Tracker, write, cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            await _implicitTransaction.EnsureStartedAsync(cancellationToken).ConfigureAwait(false);

            do
            {
                await ExecuteAsync(writes.Tracker, write, cancellationToken).ConfigureAwait(false);
                write = writes.Next();
            } while (write.Exists);
        }
        catch
        {
            FailFlush();
            await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);

            throw;
        }
    }

    private void Execute(EntityTracker tracker, in PendingWrite write)
    {
        using var command = _connection.CreateCommand();

        tracker.PrepareWrite(write, command, _binder);
        command.ExecuteNonQuery();
    }

    private async ValueTask ExecuteAsync(
        EntityTracker tracker,
        PendingWrite write,
        CancellationToken cancellationToken
    )
    {
        var command = await _connection.CreateCommandAsync(cancellationToken).ConfigureAwait(false);

        await using (command.ConfigureAwait(false))
        {
            tracker.PrepareWrite(write, command, _binder);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Executes the flush's only write, in autocommit unless the user's transaction is active, and
    /// settles a failure. It records whether the statement was sent: a failure before that (the
    /// connection did not open, the command could not be prepared) applied nothing.
    /// </summary>
    private void ExecuteAlone(EntityTracker tracker, in PendingWrite write)
    {
        var sent = false;

        try
        {
            using var command = _connection.CreateCommand();

            tracker.PrepareWrite(write, command, _binder);
            sent = true;
            command.ExecuteNonQuery();
        }
        catch (Exception failure)
        {
            _implicitTransaction.SettleFailedStatement(failure, sent);

            throw;
        }
    }

    private async ValueTask ExecuteAloneAsync(
        EntityTracker tracker,
        PendingWrite write,
        CancellationToken cancellationToken
    )
    {
        var sent = false;

        try
        {
            var command = await _connection
                .CreateCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            await using (command.ConfigureAwait(false))
            {
                tracker.PrepareWrite(write, command, _binder);
                sent = true;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception failure)
        {
            _implicitTransaction.SettleFailedStatement(failure, sent);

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
