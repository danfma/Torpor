using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Fetches one collection association for a stateless criteria query (ADR-0033, Decision 5): reads
/// the children untracked in one statement after the root rows (scalar for one owner, array with
/// <see cref="GroupedEntityList{TEntity, TRows}"/> for more), populates inverse owner back-references
/// without extra queries, and fills each owner's existing bag read-only after all fetches of the
/// call succeed.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class StatelessCollectionFetch<TChild>(
    IQueryOrigin origin,
    IParameterBinder binder,
    UntrackedEntities<TChild> childReader,
    CollectionLoader<TChild> loader,
    OneToManyEdge edge,
    FetchSelects selects
) : FetchedAssociation
    where TChild : class
{
    private readonly CollectionFieldReader _field = edge.Field;
    private readonly OwnerReference? _ownerReference = edge.OwnsKey ? null : edge.OwnerReference;
    private readonly List<object> _owners = [];

    private List<TChild>[]? _children;

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        if (!SelectOwners(parents))
        {
            _children = [];

            return;
        }

        if (_owners.Count == 1)
        {
            var rows = QueryOf(PrepareSingle(_owners[0]))
                .Read<List<TChild>, EntityRowList<TChild, UntrackedOrderedRows<TChild>>>(
                    new(new(childReader)),
                    CommandBehavior.Default
                );

            _children = [rows];

            return;
        }

        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch();

        try
        {
            _children = QueryOf(command)
                .Read<List<TChild>[], GroupedEntityList<TChild, UntrackedOrderedRows<TChild>>>(
                    new(new(childReader), keys, selects.ForeignKey, progress),
                    CommandBehavior.Default
                );
        }
        catch (Exception failure) when (CollectionChildrenReader.IsArrayBinding(failure, progress))
        {
            throw CollectionChildrenReader.ArrayNotBound(failure);
        }
    }

    public override async ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
    {
        if (!SelectOwners(parents))
        {
            _children = [];

            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (_owners.Count == 1)
        {
            var rows = await QueryOf(PrepareSingle(_owners[0]))
                .ReadAsync<List<TChild>, EntityRowList<TChild, UntrackedOrderedRows<TChild>>>(
                    new(new(childReader)),
                    CommandBehavior.Default,
                    cancellationToken
                )
                .ConfigureAwait(false);

            _children = [rows];

            return;
        }

        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch();

        try
        {
            _children = await QueryOf(command)
                .ReadAsync<List<TChild>[], GroupedEntityList<TChild, UntrackedOrderedRows<TChild>>>(
                    new(new(childReader), keys, selects.ForeignKey, progress),
                    CommandBehavior.Default,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (CollectionChildrenReader.IsArrayBinding(failure, progress))
        {
            throw CollectionChildrenReader.ArrayNotBound(failure);
        }
    }

    public override void Fill()
    {
        var children = _children
            ?? throw new InvalidOperationException(
                "A collection fetch is filled only after it executed, once."
            );

        for (var i = 0; i < _owners.Count; i++)
        {
            var owner = _owners[i];
            var rows = children[i];

            if (_ownerReference is not null)
            {
                foreach (var child in rows)
                {
                    _ownerReference.Write(child, owner);
                }
            }

            BagOf(owner).FillLoaded(rows);
        }

        _children = null;
    }

    private bool SelectOwners(IReadOnlyList<object> parents)
    {
        _children = null;
        _owners.Clear();

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var parent in parents)
        {
            if (
                !seen.Add(parent)
                || _field.Read(parent) is not PersistentBag<TChild> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, loader)
                || !ReferenceEquals(bag.Owner, parent)
            )
            {
                continue;
            }

            _owners.Add(parent);
        }

        return _owners.Count > 0;
    }

    private DbCommand PrepareSingle(object owner) =>
        PrepareCommand((selects, binder, childReader, owner), static (command, state) =>
        {
            command.CommandText = state.selects.Single;

            var sink = new ParameterSink(command.Parameters, state.binder);

            state.selects.OwnerKey.Bind(state.owner, sink);
            state.childReader.BindTenant(sink);
        });

    private (DbCommand Command, KeyBatch Keys) PrepareBatch()
    {
        var collector = new KeyCollector(binder, selects.ForeignKey.Count);

        var command = PrepareCommand(
            (selects, binder, childReader, _owners, collector),
            static (cmd, state) =>
            {
                cmd.CommandText = state.selects.Array;

                foreach (var owner in state._owners)
                {
                    state.selects.OwnerKey.Bind(owner, state.collector.Sink());
                    state.collector.EndKey();
                }

                state.collector.BindArray(cmd.Parameters);
                state.childReader.BindTenant(new ParameterSink(cmd.Parameters, state.binder));
            }
        );

        return (command, collector.Keys);
    }

    private DbCommand PrepareCommand<TState>(TState state, Action<DbCommand, TState> prepare)
    {
        origin.Connection.Guard.Enter();

        try
        {
            return origin.Connection.CreatePrepared(state, prepare);
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }

    private QueryCommand QueryOf(DbCommand command) =>
        new(origin.Connection, command, origin.Transactions);

    private PersistentBag<TChild> BagOf(object owner) => (PersistentBag<TChild>)_field.Read(owner)!;
}
