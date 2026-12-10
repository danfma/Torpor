using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Locking;

/// <summary>
/// <see cref="LockMode.Force"/> (ADR-0020, Amendment 4): NHibernate's explicit increment. Of a
/// versioned entity the session tracks, it sends at once, in the user's transaction, the
/// version-only update an owner guard sends (ADR-0024, Decision 2), which takes the row's lock and
/// increments its version, and moves the entity to the version the row now holds.
/// </summary>
/// <remarks>
/// <para>
/// It remembers nothing: the entity ends as an entity loaded at the new version, so a later flush
/// of a column change is an ordinary checked update, which increments again, and two calls
/// increment twice. A stale row (no row answered) throws and leaves the entity as it was.
/// </para>
/// <para>
/// Like <see cref="PessimisticLocks"/> it is a value created per call from the session's own parts,
/// follows the same <see cref="LockTransactionRule"/> and runs its statement through
/// <see cref="QueryCommand"/>, so a failed driver call tells the user's transaction.
/// </para>
/// </remarks>
internal readonly struct ExplicitVersionIncrement
{
    private readonly SessionConnection _connection;
    private readonly IParameterBinder _binder;
    private readonly IUserTransactionSource _transactions;

    /// <param name="connection">The session's connection.</param>
    /// <param name="binder">The binder of the connection's driver.</param>
    /// <param name="transactions">The source of the session's user transaction, read at each call.</param>
    public ExplicitVersionIncrement(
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

    /// <summary>Gets an entity the session tracks by identifier, after incrementing its version.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <returns>The tracked instance; <see langword="null"/> when it is marked for deletion.</returns>
    /// <exception cref="InvalidOperationException">
    /// The session has no user transaction, the entity has no version, the session does not track the
    /// identifier, or another statement of the session is reading.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The entity's row is gone, changed or no longer visible.</exception>
    public TEntity? Get<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        Rule.RequireTransaction();
        RequireVersion(tracker);

        var tracked = TrackedBy(tracker, id);

        if (tracked is not null)
        {
            Increment(tracker, tracked);
        }

        return tracked;
    }

    /// <summary>Gets an entity the session tracks by identifier, after incrementing its version, asynchronously; see <see cref="Get"/>.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>The tracked instance, or <see langword="null"/>.</returns>
    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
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

        RequireVersion(tracker);

        var tracked = TrackedBy(tracker, id);

        if (
            tracked is null
            || !LockTargets.NeedsStatement(tracker, tracked, LockTargets.ForceAdvice, out var index)
        )
        {
            return new ValueTask<TEntity?>(tracked);
        }

        // Usage errors, so they throw from the call itself.
        tracker.EnsureIdentifierUnaltered(index);
        _connection.Guard.ThrowIfReading();

        return IncrementedAsync(tracker, tracked, index, cancellationToken);
    }

    /// <summary>Increments the version of an entity the session tracks.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The entity.</param>
    /// <exception cref="InvalidOperationException">
    /// The session has no user transaction, the entity has no version, the session does not track it
    /// or it is marked for deletion, or another statement of the session is reading.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The entity's row is gone, changed or no longer visible.</exception>
    public void Lock<TEntity>(EntityTracker<TEntity> tracker, TEntity entity)
        where TEntity : class
    {
        Rule.RequireTransaction();
        RequireVersion(tracker);
        Increment(tracker, entity);
    }

    /// <summary>Increments the version of an entity the session tracks, asynchronously; see <see cref="Lock"/>.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A task that completes once the version is incremented.</returns>
    public ValueTask LockAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        Rule.RequireTransaction();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        RequireVersion(tracker);

        if (!LockTargets.NeedsStatement(tracker, entity, LockTargets.ForceAdvice, out var index))
        {
            return ValueTask.CompletedTask;
        }

        // Usage errors, so they throw from the call itself.
        tracker.EnsureIdentifierUnaltered(index);
        _connection.Guard.ThrowIfReading();

        return IncrementAsync(tracker, index, cancellationToken);
    }

    private void Increment<TEntity>(EntityTracker<TEntity> tracker, TEntity entity)
        where TEntity : class
    {
        if (!LockTargets.NeedsStatement(tracker, entity, LockTargets.ForceAdvice, out var index))
        {
            return;
        }

        tracker.EnsureIdentifierUnaltered(index);
        _connection.Guard.ThrowIfReading();

        var statement = Statement(tracker, index);

        try
        {
            tracker.AcceptIncrement(index, Executed(statement, tracker.HasGeneratedVersion));
        }
        catch
        {
            Rule.FailTransactionOfFailedStatement();

            throw;
        }
    }

    private async ValueTask<TEntity?> IncrementedAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        int index,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        await IncrementAsync(tracker, index, cancellationToken).ConfigureAwait(false);

        return entity;
    }

    private async ValueTask IncrementAsync<TEntity>(
        EntityTracker<TEntity> tracker,
        int index,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var statement = Statement(tracker, index);

        try
        {
            var outcome = await ExecutedAsync(
                    statement,
                    tracker.HasGeneratedVersion,
                    cancellationToken
                )
                .ConfigureAwait(false);

            tracker.AcceptIncrement(index, outcome);
        }
        catch
        {
            Rule.FailTransactionOfFailedStatement();

            throw;
        }
    }

    /// <summary>Prepares the version-only update of an entry, CPU only, and hands its command to the <see cref="QueryCommand"/> that executes and disposes it.</summary>
    private QueryCommand Statement<TEntity>(EntityTracker<TEntity> tracker, int index)
        where TEntity : class
    {
        var command = _connection.CreatePrepared(
            (tracker, index, binder: _binder),
            static (command, state) =>
                state.tracker.PrepareIncrement(state.index, command, state.binder)
        );

        return new QueryCommand(_connection, command, _transactions);
    }

    /// <summary>Runs the statement the way its kind of version answers: a generated version is read, a counter's rows are counted.</summary>
    private static IncrementOutcome Executed(QueryCommand statement, bool generated) =>
        generated
            ? IncrementOutcome.ByVersion(
                statement.Read<uint?, ForcedVersionRow>(default, CommandBehavior.SingleRow)
            )
            : IncrementOutcome.ByRows(statement.ExecuteNonQuery());

    private static async ValueTask<IncrementOutcome> ExecutedAsync(
        QueryCommand statement,
        bool generated,
        CancellationToken cancellationToken
    ) =>
        generated
            ? IncrementOutcome.ByVersion(
                await statement
                    .ReadAsync<uint?, ForcedVersionRow>(
                        default,
                        CommandBehavior.SingleRow,
                        cancellationToken
                    )
                    .ConfigureAwait(false)
            )
            : IncrementOutcome.ByRows(
                await statement.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false)
            );

    /// <summary>Finds the instance the session tracks under an identifier: a miss is refused, a removed entity is <see langword="null"/>.</summary>
    /// <exception cref="InvalidOperationException">The session does not track the identifier.</exception>
    private static TEntity? TrackedBy<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        tracker.TryFind(id, out var tracked)
            ? tracked
            : throw new InvalidOperationException(
                $"LockMode.Force applies to an entity the session already loaded, and {typeof(TEntity)} with this identifier is not tracked: Get it first (with LockMode.Upgrade if its row must be locked), then Lock(entity, LockMode.Force)."
            );

    /// <summary>Refuses an entity type without a version: there is nothing to increment.</summary>
    /// <exception cref="InvalidOperationException">The entity type has no version.</exception>
    private static void RequireVersion<TEntity>(EntityTracker<TEntity> tracker)
        where TEntity : class
    {
        if (!tracker.IsVersioned)
        {
            throw new InvalidOperationException(
                $"LockMode.Force increments the version of an entity, and {typeof(TEntity)} has none: lock it with LockMode.Upgrade or LockMode.UpgradeNoKey instead."
            );
        }
    }
}
