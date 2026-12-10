using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Reads the targets of references by their keys for <c>Initialize</c> (ADR-0022, Decision 4): the
/// target's <c>SELECT</c> by one key, or by an array of keys for more, through the same tracked entity
/// path as a native query, so every row joins the identity map as ADR-0006, Decision 9 says. It never
/// flushes, and it stages into the call's staging, which the caller publishes once every key resolved.
/// </summary>
internal sealed class ReferenceTargetsReader
{
    private readonly UnflushedOrigin _origin;
    private readonly EntityTrackers _trackers;
    private readonly IParameterBinder _binder;

    /// <param name="session">The session whose connection, transaction and trackers the reads use.</param>
    /// <param name="trackers">The session's trackers.</param>
    /// <param name="binder">The binder of the session's driver.</param>
    public ReferenceTargetsReader(
        IQueryOrigin session,
        EntityTrackers trackers,
        IParameterBinder binder
    )
    {
        _origin = new UnflushedOrigin(session);
        _trackers = trackers;
        _binder = binder;
    }

    /// <summary>Throws what any load throws first: an unusable session, or a statement that is reading.</summary>
    public void ThrowIfCannotLoad()
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();
    }

    /// <summary>Reads the targets of <paramref name="keys"/> in one statement.</summary>
    /// <typeparam name="TTarget">The target entity.</typeparam>
    /// <typeparam name="TId">The identifier type of the target.</typeparam>
    /// <param name="keys">The distinct keys no tracked target answers; at least one.</param>
    /// <param name="staging">The call's staging outside an explicit transaction; otherwise <see langword="null"/>.</param>
    /// <returns>The rows' entities, in row order; a key with no visible row has none.</returns>
    public List<TTarget> Read<TTarget, TId>(IReadOnlyList<TId> keys, CallStaging? staging)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var staged = Open<TTarget>(staging);
        var command = SelectOf<TTarget, TId>(keys);

        return QueryOf(command)
            .Read<List<TTarget>, EntityRowList<TTarget, EntityRows<TTarget>>>(
                new(RowsOf<TTarget>(command.CommandText).Staged(staged)),
                CommandBehavior.Default
            );
    }

    /// <summary>Reads the targets asynchronously; see <see cref="Read{TTarget, TId}"/>.</summary>
    public ValueTask<List<TTarget>> ReadAsync<TTarget, TId>(
        IReadOnlyList<TId> keys,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var staged = Open<TTarget>(staging);
        var command = SelectOf<TTarget, TId>(keys);

        return QueryOf(command)
            .ReadAsync<List<TTarget>, EntityRowList<TTarget, EntityRows<TTarget>>>(
                new(RowsOf<TTarget>(command.CommandText).Staged(staged)),
                CommandBehavior.Default,
                cancellationToken
            );
    }

    /// <summary>Opens the target tracker's set in the call's staging; inside an explicit transaction nothing stages.</summary>
    private bool Open<TTarget>(CallStaging? staging)
        where TTarget : class
    {
        if (staging is null)
        {
            return false;
        }

        staging.Open(_trackers.For<TTarget>());

        return true;
    }

    /// <summary>Prepares the select of the keys, CPU only; a failure to prepare disposes the command.</summary>
    private DbCommand SelectOf<TTarget, TId>(IReadOnlyList<TId> keys)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var tracker = _trackers.For<TTarget, TId>();
        var command = _origin.Connection.CreateCommand();

        try
        {
            if (keys.Count == 1)
            {
                tracker.PrepareSelectById(keys[0], command, _binder);
            }
            else
            {
                tracker.PrepareSelectByKeys(keys, command, _binder);
            }
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return command;
    }

    private QueryCommand QueryOf(DbCommand command) =>
        new(_origin.Connection, command, _origin.Transactions);

    private EntityRows<TTarget> RowsOf<TTarget>(string select)
        where TTarget : class =>
        new(_trackers.For<TTarget>(), _trackers.ColumnMapsOf<TTarget>(), select);
}
