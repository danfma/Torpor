using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Reads the children of a collection for its session (ADR-0009, Decision 3): the select by the
/// owner's key runs through the same tracked entity path as a native entity query, so every row
/// joins the identity map as ADR-0006, Decision 9 says (staged outside an explicit transaction),
/// but it never flushes, and a child the session marked for deletion is left out.
/// </summary>
internal sealed class CollectionChildrenReader
{
    private readonly UnflushedOrigin _origin;
    private readonly EntityTrackers _trackers;
    private readonly IParameterBinder _binder;

    /// <param name="session">The session whose connection, transaction and trackers the reads use.</param>
    /// <param name="trackers">The session's trackers.</param>
    /// <param name="binder">The binder of the session's driver.</param>
    public CollectionChildrenReader(
        IQueryOrigin session,
        EntityTrackers trackers,
        IParameterBinder binder
    )
    {
        _origin = new UnflushedOrigin(session);
        _trackers = trackers;
        _binder = binder;
    }

    /// <summary>Selects the children of one collection by the owner's key.</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="select">The rendered select of the collection edge, bound by the owner's key.</param>
    /// <param name="ownerKey">The owner's key, as its persistence binds it.</param>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>The children the session did not delete, tracked by the session.</returns>
    public IList<TChild> ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner
    )
        where TChild : class
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();

        var command = SelectOf<TChild>(select, ownerKey, owner);
        var staged = EntityQueryRun.Stages(_origin);

        var children = EntityQueryRun.Run<IList<TChild>, EntityList<TChild, EntityRows<TChild>>>(
            _origin,
            command,
            new EntityList<TChild, EntityRows<TChild>>(RowsOf<TChild>(select).Staged(staged)),
            staged
        );

        return WithoutRemoved(children);
    }

    /// <summary>Selects the children of one collection asynchronously; see <see cref="ReadChildren{TChild}"/>.</summary>
    public async ValueTask<IList<TChild>> ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        CancellationToken cancellationToken
    )
        where TChild : class
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();
        cancellationToken.ThrowIfCancellationRequested();

        var command = SelectOf<TChild>(select, ownerKey, owner);
        var staged = EntityQueryRun.Stages(_origin);

        var children = await EntityQueryRun
            .RunAsync<IList<TChild>, EntityList<TChild, EntityRows<TChild>>>(
                _origin,
                command,
                new EntityList<TChild, EntityRows<TChild>>(RowsOf<TChild>(select).Staged(staged)),
                staged,
                cancellationToken
            )
            .ConfigureAwait(false);

        return WithoutRemoved(children);
    }

    /// <summary>Prepares the select of a collection's children, CPU only; a failure to prepare disposes the command.</summary>
    private DbCommand SelectOf<TChild>(string select, ICollectionOwnerKey ownerKey, object owner)
        where TChild : class
    {
        var command = _origin.Connection.CreateCommand();

        try
        {
            command.CommandText = select;
            var sink = new ParameterSink(command.Parameters, _binder);

            ownerKey.Bind(owner, sink);
            _trackers.For<TChild>().BindTenant(sink);
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return command;
    }

    private EntityRows<TChild> RowsOf<TChild>(string select)
        where TChild : class =>
        new(_trackers.For<TChild>(), _trackers.ColumnMapsOf<TChild>(), select);

    /// <summary>A collection of loaded children never holds one the session deleted (ADR-0009, Decision 3).</summary>
    private List<TChild> WithoutRemoved<TChild>(IList<TChild> children)
        where TChild : class
    {
        var tracker = _trackers.For<TChild>();
        var kept = new List<TChild>(children.Count);

        foreach (var child in children)
        {
            if (tracker.StandingOf(child) != EntityStanding.Removed)
            {
                kept.Add(child);
            }
        }

        return kept;
    }
}
