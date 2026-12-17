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
/// but it never flushes, and a child the session marked for deletion is left out. A lazy or batched
/// load is an implicit read: it tracks in the session's <c>DefaultReadOnly</c> mode and promotes
/// nothing; a fetch reads in its query's mode (ADR-0032, Decisions 4 and 5).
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
        ITrackedQueryOrigin session,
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
    public List<TChild> ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner
    )
        where TChild : class
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();

        var tracker = _trackers.For<TChild>();
        var command = CollectionBatchQuery.PrepareSingle(
            _origin.Connection,
            _binder,
            select,
            ownerKey,
            owner,
            new TrackerTenant<TChild>(tracker)
        );
        var staged = EntityQueryRun.Stages(_origin);

        var children = EntityQueryRun.Run<List<TChild>, EntityRowList<TChild, EntityRows<TChild>>>(
            _origin,
            command,
            new EntityRowList<TChild, EntityRows<TChild>>(
                RowsOf(tracker, select, ImplicitMode).Staged(staged)
            ),
            staged
        );

        return WithoutRemoved(tracker, children);
    }

    /// <summary>Selects the children of one collection asynchronously; see <see cref="ReadChildren{TChild}"/>.</summary>
    public async ValueTask<List<TChild>> ReadChildrenAsync<TChild>(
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

        var tracker = _trackers.For<TChild>();
        var command = CollectionBatchQuery.PrepareSingle(
            _origin.Connection,
            _binder,
            select,
            ownerKey,
            owner,
            new TrackerTenant<TChild>(tracker)
        );
        var staged = EntityQueryRun.Stages(_origin);

        var children = await EntityQueryRun
            .RunAsync<List<TChild>, EntityRowList<TChild, EntityRows<TChild>>>(
                _origin,
                command,
                new EntityRowList<TChild, EntityRows<TChild>>(
                    RowsOf(tracker, select, ImplicitMode).Staged(staged)
                ),
                staged,
                cancellationToken
            )
            .ConfigureAwait(false);

        return WithoutRemoved(tracker, children);
    }

    /// <summary>Throws what any load throws first: an unusable session, or a statement that is reading.</summary>
    public void ThrowIfCannotLoad()
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();
    }

    /// <summary>Selects the children of several owners in one statement keyed by an array (ADR-0017, Decision 3).</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="request">The owners and the select.</param>
    /// <returns>One list per owner, the touched owner's first, each without the children the session deleted.</returns>
    public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
        where TChild : class
    {
        ThrowIfCannotLoad();

        var tracker = _trackers.For<TChild>();
        var staged = EntityQueryRun.Stages(_origin);

        var groups = CollectionBatchQuery.ExecuteGroups<
            TChild,
            EntityRows<TChild>,
            BatchGroupExecutor<TChild>,
            TrackerTenant<TChild>
        >(
            _origin.Connection,
            _binder,
            request,
            new TrackerTenant<TChild>(tracker),
            RowsOf(tracker, request.CommandText, ImplicitMode).Staged(staged),
            new BatchGroupExecutor<TChild>(_origin, staged)
        );

        return WithoutRemoved(tracker, groups);
    }

    /// <summary>Selects the children of several owners asynchronously; see <see cref="ReadChildrenBatch{TChild}"/>.</summary>
    public async ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    )
        where TChild : class
    {
        ThrowIfCannotLoad();
        cancellationToken.ThrowIfCancellationRequested();

        var tracker = _trackers.For<TChild>();
        var staged = EntityQueryRun.Stages(_origin);

        var groups = await CollectionBatchQuery
            .ExecuteGroupsAsync<
                TChild,
                EntityRows<TChild>,
                BatchGroupExecutor<TChild>,
                TrackerTenant<TChild>
            >(
                _origin.Connection,
                _binder,
                request,
                new TrackerTenant<TChild>(tracker),
                RowsOf(tracker, request.CommandText, ImplicitMode).Staged(staged),
                new BatchGroupExecutor<TChild>(_origin, staged),
                cancellationToken
            )
            .ConfigureAwait(false);

        return WithoutRemoved(tracker, groups);
    }

    /// <summary>
    /// Selects the children of the collections a query fetches (ADR-0017, Decision 5) inside that
    /// query's call, which already ran its flush and owns the transaction: each statement runs through
    /// its own <see cref="QueryCommand"/> with the same failure reaction, and stages into the call's
    /// staging, which publishes nothing here.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="request">The fetched owners and the select: scalar for one owner, array for more.</param>
    /// <param name="staging">The call's staging; <see langword="null"/> inside an explicit transaction.</param>
    /// <param name="mode">How the fetch tracks the children: its query's mode, or an implicit one for <c>Initialize</c>.</param>
    /// <returns>One list per owner, in the order of the request's owners.</returns>
    public List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class
    {
        var tracker = _trackers.For<TChild>();
        var staged = Open(staging, tracker);

        return WithoutRemoved(
            tracker,
            CollectionBatchQuery.Fetch<
                TChild,
                EntityRows<TChild>,
                CollectionBatchQuery.UncheckedPrepare,
                TrackerTenant<TChild>
            >(
                _origin.Connection,
                _origin.Transactions,
                _binder,
                request,
                new TrackerTenant<TChild>(tracker),
                RowsOf(tracker, request.CommandText, mode).Staged(staged)
            )
        );
    }

    /// <summary>Selects the fetched children asynchronously; see <see cref="FetchChildren{TChild}"/>.</summary>
    public async ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class
    {
        var tracker = _trackers.For<TChild>();
        var staged = Open(staging, tracker);

        var groups = await CollectionBatchQuery
            .FetchAsync<
                TChild,
                EntityRows<TChild>,
                CollectionBatchQuery.UncheckedPrepare,
                TrackerTenant<TChild>
            >(
                _origin.Connection,
                _origin.Transactions,
                _binder,
                request,
                new TrackerTenant<TChild>(tracker),
                RowsOf(tracker, request.CommandText, mode).Staged(staged),
                cancellationToken
            )
            .ConfigureAwait(false);

        return WithoutRemoved(tracker, groups);
    }

    /// <summary>Opens the child tracker's set in the call's staging; inside an explicit transaction nothing stages.</summary>
    private static bool Open<TChild>(CallStaging? staging, EntityTracker<TChild> tracker)
        where TChild : class
    {
        if (staging is null)
        {
            return false;
        }

        staging.Open(tracker);

        return true;
    }

    private static List<TChild>[] WithoutRemoved<TChild>(
        EntityTracker<TChild> tracker,
        List<TChild>[] groups
    )
        where TChild : class
    {
        for (var i = 0; i < groups.Length; i++)
        {
            groups[i] = WithoutRemoved(tracker, groups[i]);
        }

        return groups;
    }

    /// <summary>Gets the mode of a lazy or batched load: the session's default, promoting nothing (ADR-0032, Decision 5).</summary>
    private ReadMode ImplicitMode => _origin.ImplicitReadMode;

    private EntityRows<TChild> RowsOf<TChild>(
        EntityTracker<TChild> tracker,
        string select,
        ReadMode mode
    )
        where TChild : class => new(tracker, _trackers.ColumnMapsOf<TChild>(), select, mode);

    /// <summary>
    /// A collection of loaded children never holds one the session deleted (ADR-0009, Decision 3).
    /// The list read is the caller's to own and is returned as it is when none was deleted, which is
    /// nearly always, so no second list is built per owner; otherwise a copy without the deleted ones.
    /// </summary>
    private static List<TChild> WithoutRemoved<TChild>(
        EntityTracker<TChild> tracker,
        List<TChild> children
    )
        where TChild : class
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (tracker.StandingOf(children[i]) == EntityStanding.Removed)
            {
                return Kept(tracker, children);
            }
        }

        return children;
    }

    private static List<TChild> Kept<TChild>(EntityTracker<TChild> tracker, List<TChild> children)
        where TChild : class
    {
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

    private readonly struct BatchGroupExecutor<TChild>(UnflushedOrigin origin, bool staged)
        : ICollectionGroupExecutor<TChild, EntityRows<TChild>>,
            IAsyncCollectionGroupExecutor<TChild, EntityRows<TChild>>
        where TChild : class
    {
        public List<TChild>[] Execute(
            DbCommand command,
            GroupedEntityList<TChild, EntityRows<TChild>> materializer
        ) =>
            EntityQueryRun.Run<List<TChild>[], GroupedEntityList<TChild, EntityRows<TChild>>>(
                origin,
                command,
                materializer,
                staged
            );

        public ValueTask<List<TChild>[]> ExecuteAsync(
            DbCommand command,
            GroupedEntityList<TChild, EntityRows<TChild>> materializer,
            CancellationToken cancellationToken
        ) =>
            EntityQueryRun.RunAsync<List<TChild>[], GroupedEntityList<TChild, EntityRows<TChild>>>(
                origin,
                command,
                materializer,
                staged,
                cancellationToken
            );
    }

    private readonly struct TrackerTenant<TChild>(EntityTracker<TChild> tracker)
        : CollectionBatchQuery.ITenantBinding
        where TChild : class
    {
        public void Bind(ParameterSink sink) => tracker.BindTenant(sink);
    }
}
