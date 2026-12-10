using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The pessimistic locks of one session (ADR-0020): what a locked <c>Get</c> and a <c>Lock</c>
/// send for each state of the identity map, under the <see cref="LockTransactionRule"/>. The
/// session only delegates to it, and it never sees a <see cref="LockMode"/>: the entry point
/// already turned the mode into its lock node.
/// </summary>
/// <remarks>
/// <para>
/// Both statements run through <see cref="QueryCommand"/>, whose boundary tells the user's
/// transaction when a driver call fails, so a lock that cannot be taken (the driver's exception,
/// unchanged) makes an owned transaction rollback-only and discards a supplied session.
/// </para>
/// <para>
/// It never flushes: pending changes stay pending and are written, in the same transaction, under
/// the lock. A value created per call from the session's own parts: it holds no state.
/// </para>
/// </remarks>
internal readonly struct PessimisticLocks
{
    private readonly SessionConnection _connection;
    private readonly IParameterBinder _binder;
    private readonly IUserTransactionSource _transactions;

    /// <param name="connection">The session's connection.</param>
    /// <param name="binder">The binder of the connection's driver.</param>
    /// <param name="transactions">The source of the session's user transaction, read at each call.</param>
    public PessimisticLocks(
        SessionConnection connection,
        IParameterBinder binder,
        IUserTransactionSource transactions
    )
    {
        _connection = connection;
        _binder = binder;
        _transactions = transactions;
    }

    /// <summary>Gets what a lock asks of the user's transaction, read from the session's source at each use.</summary>
    private LockTransactionRule Rule => new(_transactions);

    /// <summary>Gets an entity by identifier with its row locked (ADR-0020, Decision 3).</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <returns>The entity; <see langword="null"/> when no visible row has the identifier, or it is marked for deletion.</returns>
    /// <exception cref="InvalidOperationException">The session has no user transaction, or another statement of it is reading.</exception>
    /// <exception cref="StaleObjectStateException">The row of a tracked entity is gone, changed or no longer visible.</exception>
    public TEntity? Get<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        SqlRowLock rowLock
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        Rule.RequireTransaction();

        if (!tracker.TryFind(id, out var tracked))
        {
            return Load(tracker, id, rowLock);
        }

        if (tracked is not null)
        {
            LockTracked(tracker, tracked, rowLock);
        }

        return tracked;
    }

    /// <summary>Gets an entity by identifier with its row locked, asynchronously; see <see cref="Get"/>.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>The entity, or <see langword="null"/>.</returns>
    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        SqlRowLock rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        Rule.RequireTransaction();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (!tracker.TryFind(id, out var tracked))
        {
            // A usage error, so it throws from the call itself, as the plain GetAsync does.
            _connection.Guard.ThrowIfReading();

            return LoadAsync(tracker, id, rowLock, cancellationToken);
        }

        if (tracked is null || !NeedsStatement(tracker, tracked, out var index))
        {
            return new ValueTask<TEntity?>(tracked);
        }

        _connection.Guard.ThrowIfReading();

        return VerifiedAsync(tracker, tracked, index, rowLock, cancellationToken);
    }

    /// <summary>Locks the row of an entity the session tracks (ADR-0020, Decision 4).</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <exception cref="InvalidOperationException">
    /// The session has no user transaction, the entity is not tracked by it or is marked for
    /// deletion, or another statement of the session is reading.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The entity's row is gone, changed or no longer visible.</exception>
    public void Lock<TEntity>(EntityTracker<TEntity> tracker, TEntity entity, SqlRowLock rowLock)
        where TEntity : class
    {
        Rule.RequireTransaction();
        LockTracked(tracker, entity, rowLock);
    }

    /// <summary>Locks the row of an entity the session tracks, asynchronously; see <see cref="Lock"/>.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A task that completes once the row is locked.</returns>
    public ValueTask LockAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        SqlRowLock rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        Rule.RequireTransaction();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        if (!NeedsStatement(tracker, entity, out var index))
        {
            return ValueTask.CompletedTask;
        }

        // A usage error, so it throws from the call itself.
        _connection.Guard.ThrowIfReading();

        return VerifyAsync(tracker, index, rowLock, cancellationToken);
    }

    /// <summary>
    /// Reads the row of an identifier the session does not track, with the lock. A miss is a
    /// statement: refused while another executes, before the command is created or a converter
    /// binds the key (ADR-0006, Decision 11).
    /// </summary>
    private TEntity? Load<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        SqlRowLock rowLock
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        _connection.Guard.ThrowIfReading();

        try
        {
            return LockedSelect(tracker, id, rowLock)
                .Read<TEntity?, LockedEntityById<TEntity, TId>>(
                    new LockedEntityById<TEntity, TId>(tracker, id),
                    CommandBehavior.SingleRow
                );
        }
        catch (StaleObjectStateException)
        {
            Rule.FailTransactionOfStaleRow();

            throw;
        }
    }

    private async ValueTask<TEntity?> LoadAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        SqlRowLock rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        try
        {
            return await LockedSelect(tracker, id, rowLock)
                .ReadAsync<TEntity?, LockedEntityById<TEntity, TId>>(
                    new LockedEntityById<TEntity, TId>(tracker, id),
                    CommandBehavior.SingleRow,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (StaleObjectStateException)
        {
            Rule.FailTransactionOfStaleRow();

            throw;
        }
    }

    /// <summary>Locks the row of a tracked instance, when its entry has one.</summary>
    private void LockTracked<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        SqlRowLock rowLock
    )
        where TEntity : class
    {
        if (!NeedsStatement(tracker, entity, out var index))
        {
            return;
        }

        _connection.Guard.ThrowIfReading();

        var answered = Verification(tracker, index, rowLock)
            .Read<bool, LockedRowAnswer>(default, CommandBehavior.SingleRow);

        if (!answered)
        {
            throw Stale(tracker, index);
        }
    }

    /// <summary>Locks and verifies the row of a loaded entry, then gives its entity.</summary>
    private async ValueTask<TEntity?> VerifiedAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        int index,
        SqlRowLock rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        await VerifyAsync(tracker, index, rowLock, cancellationToken).ConfigureAwait(false);

        return entity;
    }

    private async ValueTask VerifyAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        int index,
        SqlRowLock rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var answered = await Verification(tracker, index, rowLock)
            .ReadAsync<bool, LockedRowAnswer>(default, CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);

        if (!answered)
        {
            throw Stale(tracker, index);
        }
    }

    /// <summary>The failure of a lock whose entry's row did not answer, once the user's transaction was told of it.</summary>
    private StaleObjectStateException Stale<TEntity>(EntityTracker<TEntity> tracker, int index)
        where TEntity : class
    {
        Rule.FailTransactionOfStaleRow();

        return tracker.StaleAt(index);
    }

    /// <summary>
    /// Prepares the locked select of one identifier, CPU only, and hands its command to the
    /// <see cref="QueryCommand"/> that executes and disposes it.
    /// </summary>
    private QueryCommand LockedSelect<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        SqlRowLock rowLock
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var command = _connection.CreatePrepared(
            (tracker, id, rowLock, binder: _binder),
            static (command, state) =>
                state.tracker.PrepareSelectByIdLocked(
                    state.id,
                    state.rowLock,
                    command,
                    state.binder
                )
        );

        return new QueryCommand(_connection, command, _transactions);
    }

    /// <summary>Prepares the statement that locks and verifies the row of a loaded entry; see <see cref="LockedSelect"/>.</summary>
    private QueryCommand Verification<TEntity>(
        EntityTracker<TEntity> tracker,
        int index,
        SqlRowLock rowLock
    )
        where TEntity : class
    {
        var command = _connection.CreatePrepared(
            (tracker, index, rowLock, binder: _binder),
            static (command, state) =>
                state.tracker.PrepareLock(state.index, state.rowLock, command, state.binder)
        );

        return new QueryCommand(_connection, command, _transactions);
    }

    /// <summary>
    /// Tells whether locking an instance sends a statement, and finds its entry: a loaded entity
    /// does; one added and not flushed does not, because its row does not exist yet and its
    /// <c>INSERT</c> will hold the row's lock until the transaction ends.
    /// </summary>
    /// <exception cref="InvalidOperationException">The instance is not tracked by this session, or is marked for deletion.</exception>
    internal static bool NeedsStatement<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        out int index
    )
        where TEntity : class =>
        tracker.EntryOf(entity, out index) switch
        {
            EntityStanding.Loaded => true,
            EntityStanding.New => false,
            _ => throw new InvalidOperationException(
                "Lock reattaches nothing: the entity is not tracked by this session, or is marked for deletion. Get it in this session, with the lock mode, instead."
            ),
        };
}
