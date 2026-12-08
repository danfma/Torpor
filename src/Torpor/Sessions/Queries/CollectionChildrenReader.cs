using System;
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

        var progress = new ExecutionProgress();
        var (command, keys) = BatchSelectOf<TChild>(request);
        var staged = EntityQueryRun.Stages(_origin);

        try
        {
            var groups = EntityQueryRun.Run<
                List<TChild>[],
                GroupedEntityList<TChild, EntityRows<TChild>>
            >(
                _origin,
                command,
                new GroupedEntityList<TChild, EntityRows<TChild>>(
                    RowsOf<TChild>(request.Select).Staged(staged),
                    keys,
                    request.ForeignKeyColumn,
                    progress
                ),
                staged
            );

            return WithoutRemoved(groups);
        }
        catch (Exception failure) when (IsArrayBinding(failure, progress))
        {
            throw ArrayNotBound(failure);
        }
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

        var progress = new ExecutionProgress();
        var (command, keys) = BatchSelectOf<TChild>(request);
        var staged = EntityQueryRun.Stages(_origin);

        try
        {
            var groups = await EntityQueryRun
                .RunAsync<List<TChild>[], GroupedEntityList<TChild, EntityRows<TChild>>>(
                    _origin,
                    command,
                    new GroupedEntityList<TChild, EntityRows<TChild>>(
                        RowsOf<TChild>(request.Select).Staged(staged),
                        keys,
                        request.ForeignKeyColumn,
                        progress
                    ),
                    staged,
                    cancellationToken
                )
                .ConfigureAwait(false);

            return WithoutRemoved(groups);
        }
        catch (Exception failure) when (IsArrayBinding(failure, progress))
        {
            throw ArrayNotBound(failure);
        }
    }

    /// <summary>
    /// Prepares the select by the owners' keys, CPU only: the touched owner's key throws its tenant
    /// check as a single load does, then the candidates', then one array parameter and the tenant.
    /// </summary>
    private (DbCommand Command, KeyBatch Keys) BatchSelectOf<TChild>(CollectionBatchRequest request)
        where TChild : class
    {
        var collector = new KeyCollector(_binder);
        var command = _origin.Connection.CreateCommand();

        try
        {
            command.CommandText = request.Select;

            Collect(collector, request.OwnerKey, request.Touched);

            foreach (var candidate in request.Candidates)
            {
                Collect(collector, request.OwnerKey, candidate);
            }

            collector.BindArray(command.Parameters);
            _trackers.For<TChild>().BindTenant(new ParameterSink(command.Parameters, _binder));

            return (command, collector.Keys);
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    private static void Collect(KeyCollector collector, ICollectionOwnerKey ownerKey, object owner)
    {
        ownerKey.Bind(owner, collector.Sink());
        collector.EndKey();
    }

    /// <summary>An <see cref="InvalidCastException"/> or <see cref="NotSupportedException"/> before the first row: the driver could not write the array.</summary>
    private static bool IsArrayBinding(Exception failure, ExecutionProgress progress) =>
        !progress.Reading && failure is InvalidCastException or NotSupportedException;

    private static InvalidOperationException ArrayNotBound(Exception failure) =>
        new(
            "Binding the keys of a batch or fetch load as one array parameter failed: the data source must bind array parameters; see the database provider's documentation.",
            failure
        );

    private List<TChild>[] WithoutRemoved<TChild>(List<TChild>[] groups)
        where TChild : class
    {
        for (var i = 0; i < groups.Length; i++)
        {
            groups[i] = WithoutRemoved<TChild>(groups[i]);
        }

        return groups;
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
