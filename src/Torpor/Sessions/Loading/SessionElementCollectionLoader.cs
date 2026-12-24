using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Tracked session loader for one element collection edge (ADR-0036): supports single-owner lazy
/// loads, <c>BatchSize</c> array/unnest loading across tracked owners, and query-level fetches.
/// </summary>
internal sealed class SessionElementCollectionLoader<TElement>
    : ElementCollectionLoader<TElement>,
        IBatchMark,
        ISessionClearListener
{
    private readonly IElementCollectionSource _source;
    private readonly ElementCollectionEdge _edge;
    private readonly ICollectionOwnerKey _ownerKey;
    private readonly ITenantBinder _ownerTenant;
    private readonly string _select;
    private readonly string _arraySelect;
    private readonly ICollectionOwners? _owners;
    private readonly bool _allowDatabaseTypes;

    private int _mark;

    public SessionElementCollectionLoader(
        IElementCollectionSource source,
        Type ownerType,
        ElementCollectionEdge edge,
        CollectionSupport support,
        int index,
        ICollectionOwners? owners
    )
        : base(ownerType, edge.Collection, edge.OptimisticLock, new ElementOwnerChanges())
    {
        _source = source;
        _edge = edge;
        _ownerKey = support.OwnerKey;
        _ownerTenant = support.OwnerTenant;
        _select = support.ElementSelects[index];
        _arraySelect = support.ElementArraySelects[index];
        _owners = owners;
        _allowDatabaseTypes = support.HasDatabaseTypedKeys;
    }

    internal override bool AllowDatabaseTypes => _allowDatabaseTypes;

    internal FetchedAssociation Fetch() =>
        new ElementCollectionFetch<TElement>(
            _source,
            this,
            _edge,
            new FetchSelects(_select, _arraySelect, _edge.ForeignKey, _ownerKey),
            _ownerTenant
        );

    internal override bool IsLoadedBy(object session) => ReferenceEquals(_source, session);

    internal override void ThrowIfDisconnected(object owner)
    {
        if (_source.IsDisposed)
        {
            throw Disposed(owner);
        }
    }

    internal override List<TElement> Load(object owner)
    {
        ThrowIfDisconnected(owner);

        if (!_edge.BatchSize.Batches)
        {
            return _source.ReadElements<TElement>(_select, _ownerKey, owner, _edge, _ownerTenant);
        }

        _source.ThrowIfCannotLoad();

        var batch = Gather(owner);

        if (batch.Owners.Count == 0)
        {
            var alone = _source.ReadElements<TElement>(
                _select,
                _ownerKey,
                owner,
                _edge,
                _ownerTenant
            );

            _mark = batch.NextMark;

            return alone;
        }

        var rows = _source.ReadElementsBatch<TElement>(Request(owner, batch), _edge, _ownerTenant);

        return Distribute(rows, batch);
    }

    internal override ValueTask<List<TElement>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        if (_source.IsDisposed)
        {
            return ValueTask.FromException<List<TElement>>(Disposed(owner));
        }

        return _edge.BatchSize.Batches
            ? LoadBatchedAsync(owner, cancellationToken)
            : _source.ReadElementsAsync<TElement>(
                _select,
                _ownerKey,
                owner,
                _edge,
                _ownerTenant,
                cancellationToken
            );
    }

    private async ValueTask<List<TElement>> LoadBatchedAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        _source.ThrowIfCannotLoad();

        var batch = Gather(owner);

        if (batch.Owners.Count == 0)
        {
            var alone = await _source
                .ReadElementsAsync<TElement>(
                    _select,
                    _ownerKey,
                    owner,
                    _edge,
                    _ownerTenant,
                    cancellationToken
                )
                .ConfigureAwait(false);

            _mark = batch.NextMark;

            return alone;
        }

        var rows = await _source
            .ReadElementsBatchAsync<TElement>(
                Request(owner, batch),
                _edge,
                _ownerTenant,
                cancellationToken
            )
            .ConfigureAwait(false);

        return Distribute(rows, batch);
    }

    private Batch Gather(object touched)
    {
        var owners = new List<object>();

        if (_owners is null || !_owners.Tracks(touched))
        {
            return new Batch(owners, _mark);
        }

        var next = _owners.CollectElements(
            _edge,
            this,
            touched,
            _mark,
            _edge.BatchSize.Value - 1,
            owners
        );

        return new Batch(owners, next);
    }

    private CollectionBatchRequest Request(object touched, Batch batch) =>
        new(
            _arraySelect,
            _edge.ForeignKey,
            _ownerKey,
            touched,
            batch.Owners,
            ScalarSelect: null,
            AllowDatabaseTypes: _allowDatabaseTypes
        );

    private List<TElement> Distribute(List<TElement>[] rows, Batch batch)
    {
        for (var i = 0; i < batch.Owners.Count; i++)
        {
            BagOf(batch.Owners[i]).FillLoaded(rows[i + 1]);
        }

        _mark = batch.NextMark;

        return rows[0];
    }

    void IBatchMark.Remap(int[] map, int count)
    {
        var mark = count;

        for (var former = _mark; former < map.Length; former++)
        {
            if (map[former] >= 0)
            {
                mark = map[former];

                break;
            }
        }

        _mark = mark;
    }

    void IBatchMark.Reset() => _mark = 0;

    void ISessionClearListener.SessionCleared() => OwnerChanges.SessionCleared();

    private PersistentElementBag<TElement> BagOf(object owner) =>
        (PersistentElementBag<TElement>)_edge.ReadField(owner)!;

    internal override LazyInitializationException Evicted(object owner) =>
        LazyInitializationException.Evicted(
            typeof(TElement),
            Collection,
            _ownerKey.Identify(owner),
            OwnerType
        );

    private LazyInitializationException Disposed(object owner) =>
        new(typeof(TElement), Collection, _ownerKey.Identify(owner), OwnerType);

    private readonly record struct Batch(List<object> Owners, int NextMark);
}
