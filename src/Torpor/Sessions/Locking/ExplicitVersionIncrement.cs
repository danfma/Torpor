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
/// of a column change is an ordinary checked update. With a counter that update increments again,
/// and two calls increment twice. With <c>xmin</c> the version is the id of the writing
/// transaction, so a later write of the same transaction returns the same value and the version
/// stays equal within it. A stale row (no row answered) throws and leaves the entity as it was.
/// </para>
/// <para>
/// Like <see cref="PessimisticLocks"/> it is a value created per call from the session's own parts,
/// follows the same <see cref="LockTransactionRule"/> and runs its statement through
/// <see cref="QueryCommand"/>. Each class of failure has one owner. Everything from the driver's
/// invocation to the outcome (the call, reading the result, closing the reader, disposing the
/// command) is told by the <see cref="UserTransactionOnWriteFailure"/> reaction of
/// <see cref="QueryCommand"/>, because the update may have written. What happens once the outcome is
/// in hand (a stale row, a count or a result the provider got wrong) is told here, around
/// <see cref="EntityTracker{TEntity}.AcceptIncrement"/> alone. A failure before the driver call
/// (preparing, opening the connection, <c>Guard.Enter</c>, the last token check) sent nothing and
/// tells nothing.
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

    /// <summary>Gets the reaction of the statement, which covers it whole (see <see cref="Executed"/>).</summary>
    private UserTransactionOnWriteFailure Reaction => new(_transactions);

    /// <summary>Gets an entity the session tracks by identifier, after incrementing its version.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <param name="mode">How the call reads: a writable one promotes a read-only instance before the increment (ADR-0032, Decision 5).</param>
    /// <returns>The tracked instance; <see langword="null"/> when it is marked for deletion.</returns>
    /// <exception cref="InvalidOperationException">
    /// The session has no user transaction, the entity has no version, the session does not track the
    /// identifier, the instance stays read-only, or another statement of the session is reading.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The entity's row is gone, changed or no longer visible.</exception>
    public TEntity? Get<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id, ReadMode mode)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        Rule.RequireTransaction();
        RequireVersion(tracker);

        var tracked = TrackedBy(tracker, id, mode);

        if (tracked is not null)
        {
            Increment(tracker, tracked);
        }

        return tracked;
    }

    /// <summary>Gets an entity the session tracks by identifier, after incrementing its version, asynchronously; see <see cref="Get"/>.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="id">The identifier asked.</param>
    /// <param name="mode">How the call reads.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>The tracked instance, or <see langword="null"/>.</returns>
    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        ReadMode mode,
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

        var tracked = TrackedBy(tracker, id, mode);

        if (tracked is null || !Admits(tracker, tracked, out var index))
        {
            return new ValueTask<TEntity?>(tracked);
        }

        return IncrementedAsync(tracker, tracked, index, cancellationToken);
    }

    /// <summary>Increments the version of an entity the session tracks.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The entity.</param>
    /// <exception cref="InvalidOperationException">
    /// The session has no user transaction, the entity has no version, the session does not track it
    /// or it is marked for deletion, it is read-only, or another statement of the session is reading.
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

        if (!Admits(tracker, entity, out var index))
        {
            return ValueTask.CompletedTask;
        }

        return IncrementAsync(tracker, index, cancellationToken);
    }

    private void Increment<TEntity>(EntityTracker<TEntity> tracker, TEntity entity)
        where TEntity : class
    {
        if (!Admits(tracker, entity, out var index))
        {
            return;
        }

        var statement = Statement(tracker, index);
        var outcome = Executed(statement, tracker.HasGeneratedVersion, Reaction);

        Accept(tracker, index, outcome);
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

        var outcome = await ExecutedAsync(
                statement,
                tracker.HasGeneratedVersion,
                Reaction,
                cancellationToken
            )
            .ConfigureAwait(false);

        Accept(tracker, index, outcome);
    }

    /// <summary>
    /// The checks that come before any statement, in their one order, so no entry point can skip
    /// one: the instance must be a loaded entity (a new one needs no statement) that is not read-only
    /// (ADR-0032, Decision 6), its identifier must be the one it is tracked under, and no other
    /// statement of the session may be reading. All are
    /// usage errors, so the async twins throw them from the call itself.
    /// </summary>
    /// <returns><see langword="true"/> when a statement is to be sent for the entry at <paramref name="index"/>.</returns>
    private bool Admits<TEntity>(EntityTracker<TEntity> tracker, TEntity entity, out int index)
        where TEntity : class
    {
        if (!LockTargets.IsLoaded(tracker, entity, LockTargets.ForceAdvice, out index))
        {
            return false;
        }

        tracker.EnsureWritable(index);
        tracker.EnsureIdentifierUnaltered(index);
        _connection.Guard.ThrowIfReading();

        return true;
    }

    /// <summary>
    /// Takes the outcome of a statement that returned. Whatever it throws (the stale rule, a
    /// contract violation) comes after the statement ran, which may have written, so the user's
    /// transaction is told.
    /// </summary>
    private void Accept<TEntity>(
        EntityTracker<TEntity> tracker,
        int index,
        IncrementOutcome outcome
    )
        where TEntity : class
    {
        try
        {
            tracker.AcceptIncrement(index, outcome);
        }
        catch
        {
            Rule.FailTransaction();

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

    /// <summary>
    /// Runs the statement the way its kind of version answers: a generated version is read, a
    /// counter's rows are counted. The reaction covers the whole statement: once the driver was
    /// invoked, whatever fails (the call, reading the result, closing, disposing the command) tells
    /// the user's transaction, because the update may have written.
    /// </summary>
    private static IncrementOutcome Executed(
        QueryCommand statement,
        bool generated,
        UserTransactionOnWriteFailure reaction
    )
    {
        if (generated)
        {
            return statement.Read<
                IncrementOutcome,
                ForcedVersionRow,
                UserTransactionOnWriteFailure
            >(default, reaction, CommandBehavior.SingleRow);
        }

        return IncrementOutcome.ByRows(statement.ExecuteNonQuery(reaction));
    }

    private static async ValueTask<IncrementOutcome> ExecutedAsync(
        QueryCommand statement,
        bool generated,
        UserTransactionOnWriteFailure reaction,
        CancellationToken cancellationToken
    )
    {
        if (generated)
        {
            return await statement
                .ReadAsync<IncrementOutcome, ForcedVersionRow, UserTransactionOnWriteFailure>(
                    default,
                    reaction,
                    CommandBehavior.SingleRow,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        var affected = await statement
            .ExecuteNonQueryAsync(reaction, cancellationToken)
            .ConfigureAwait(false);

        return IncrementOutcome.ByRows(affected);
    }

    /// <summary>Finds the instance the session tracks under an identifier: a miss is refused, a removed entity is <see langword="null"/>.</summary>
    /// <exception cref="InvalidOperationException">The session does not track the identifier.</exception>
    private static TEntity? TrackedBy<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        ReadMode mode
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        tracker.TryFind(id, mode, out var tracked)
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
