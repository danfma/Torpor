using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loader of one collection edge in one session (ADR-0009, Decision 3): it selects the children
/// by foreign key through the session's tracked entity path, so every row joins the identity map
/// and a child that is already tracked is returned as it is. When the edge has a batch size it also
/// loads the collections of other tracked owners in the same statement (ADR-0017, Decision 3).
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal class SessionCollectionLoader<TChild> : CollectionLoader<TChild>, IBatchMark
    where TChild : class
{
    private readonly ICollectionSource _source;
    private readonly ICollectionOwnerKey _ownerKey;
    private readonly string _select;
    private readonly string _arraySelect;
    private readonly KeyColumns _foreignKey;
    private readonly BatchSize _batchSize;
    private readonly CollectionFieldReader _field;
    private readonly OwnerReference? _ownerReference;
    private readonly ICollectionOwners? _owners;
    private readonly bool _ownsKey;
    private readonly bool _allowDatabaseTypes;

    private int _mark;

    public SessionCollectionLoader(
        ICollectionSource source,
        Type ownerType,
        OneToManyEdge edge,
        CollectionSupport support,
        int slot,
        ICollectionOwners? owners
    )
        : base(ownerType, edge.Collection, edge.Cascade, edge.OptimisticLock)
    {
        _source = source;
        _select = support.Selects[slot];
        _arraySelect = support.ArraySelects[slot];
        _ownerKey = support.OwnerKey;
        _foreignKey = edge.ForeignKey;
        _batchSize = edge.BatchSize;
        _field = edge.Field;
        _ownerReference = edge.OwnerReference;
        _owners = owners;
        _ownsKey = edge.OwnsKey;
        _allowDatabaseTypes = support.HasDatabaseTypedKeys;
    }

    // A constructor for a collection read through a join table, which SessionJoinCollectionLoader
    // is. It holds no field more than a one-to-many needs, so its size is left alone.
    private protected SessionCollectionLoader(
        ICollectionSource source,
        Type ownerType,
        ManyToManyEdge edge,
        CollectionSupport support,
        int slot,
        int join,
        ICollectionOwners? owners
    )
        : base(ownerType, edge.Collection, edge.Cascade, edge.OptimisticLock)
    {
        _source = source;
        _select = support.Selects[slot];
        _arraySelect = support.ArraySelects[slot];
        _ownerKey = support.OwnerKey;
        _foreignKey = support.JoinReadKeys[join];
        _batchSize = edge.BatchSize;
        _field = edge.Field;
        _owners = owners;
        _allowDatabaseTypes = support.HasDatabaseTypedKeys;
    }

    internal override bool AllowDatabaseTypes => _allowDatabaseTypes;

    internal override ICollectionOwnerKey? OwnedKey => _ownsKey ? _ownerKey : null;

    internal override void LinkLoaded(IList<TChild> members, object owner)
    {
        if (!_ownsKey)
        {
            // Writes the owner into each inverse member's reference when that reference holds only
            // the owner's key (ADR-0022, Decision 4): no lookup when the owner is already in hand.
            _ownerReference?.WriteAll(members, owner);

            return;
        }

        var links = _source.OwnerLinksOf<TChild>();

        foreach (var member in members)
        {
            if (!links.TryLinkOwner(member, owner, _ownerKey, out var linked))
            {
                throw OwnerChangeRefusal.BelongsToAnotherOwner(
                    typeof(TChild).Name,
                    links.IdentifierOf(member),
                    OwnerType.Name,
                    Collection,
                    linked,
                    owner,
                    _ownerKey
                );
            }
        }
    }

    /// <summary>Creates the fetch of this edge for one query call (ADR-0017, Decision 5).</summary>
    /// <param name="mode">How the call tracks the children.</param>
    /// <returns>A fetch whose bags are this loader's.</returns>
    internal FetchedAssociation Fetch(ReadMode mode) =>
        new CollectionFetch<TChild>(
            _source,
            this,
            _field,
            new FetchSelects(_select, _arraySelect, _foreignKey, _ownerKey),
            mode
        );

    internal override bool IsLoadedBy(object session) => ReferenceEquals(_source, session);

    internal override void ThrowIfDisconnected(object owner)
    {
        if (_source.IsDisposed)
        {
            throw Disposed(owner);
        }
    }

    internal override List<TChild> Load(object owner)
    {
        ThrowIfDisconnected(owner);

        if (!_batchSize.Batches)
        {
            return _source.ReadChildren<TChild>(_select, _ownerKey, owner, Scope);
        }

        _source.ThrowIfCannotLoad();

        var batch = Gather(owner);

        if (batch.Owners.Count == 0)
        {
            var alone = _source.ReadChildren<TChild>(_select, _ownerKey, owner, Scope);

            _mark = batch.NextMark;

            return alone;
        }

        var rows = _source.ReadChildrenBatch<TChild>(Request(owner, batch));

        return Distribute(rows, batch);
    }

    internal override void EnsurePending(IList<TChild>? members)
    {
        if (members is null)
        {
            return;
        }

        foreach (var member in members)
        {
            _source.EnsureChild(member);
        }
    }

    internal override void TrackQueuedWithRow(IQueuedRowBag<TChild> bag) =>
        (_source as IQueuedRowRegistry)?.Track(bag);

    internal override void UntrackQueuedWithRow(IQueuedRowBag<TChild> bag) =>
        (_source as IQueuedRowRegistry)?.Untrack(bag);

    internal override EntityStanding StandingOf(TChild member) => _source.StandingOf(member);

    internal override ValueTask<List<TChild>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        if (_source.IsDisposed)
        {
            return ValueTask.FromException<List<TChild>>(Disposed(owner));
        }

        return _batchSize.Batches
            ? LoadBatchedAsync(owner, cancellationToken)
            : _source.ReadChildrenAsync<TChild>(
                _select,
                _ownerKey,
                owner,
                Scope,
                cancellationToken
            );
    }

    private async ValueTask<List<TChild>> LoadBatchedAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        _source.ThrowIfCannotLoad();

        var batch = Gather(owner);

        if (batch.Owners.Count == 0)
        {
            var alone = await _source
                .ReadChildrenAsync<TChild>(_select, _ownerKey, owner, Scope, cancellationToken)
                .ConfigureAwait(false);

            _mark = batch.NextMark;

            return alone;
        }

        var rows = await _source
            .ReadChildrenBatchAsync<TChild>(Request(owner, batch), cancellationToken)
            .ConfigureAwait(false);

        return Distribute(rows, batch);
    }

    /// <summary>Finds the other collections to load with the touched one, from the edge's mark.</summary>
    private Batch Gather(object touched)
    {
        var owners = new List<object>();

        // A touched owner the session does not track as itself loads alone, through the unchanged path.
        if (_owners is null || !_owners.Tracks(touched))
        {
            return new Batch(owners, _mark);
        }

        var next = _owners.Collect(_field, this, touched, _mark, _batchSize.Value - 1, owners);

        // A candidate whose queued members fail the ownership check, or with a link a load could hide,
        // is left out, never an error.
        for (var i = owners.Count - 1; i >= 0; i--)
        {
            if (BagOf(owners[i]).HasKeptLinks)
            {
                owners.RemoveAt(i);

                continue;
            }

            try
            {
                BagOf(owners[i]).EnsureQueuedPending();
            }
            catch (TenantMismatchException)
            {
                owners.RemoveAt(i);
            }
        }

        return new Batch(owners, next);
    }

    private CollectionBatchRequest Request(object touched, Batch batch) =>
        new(
            _arraySelect,
            _foreignKey,
            _ownerKey,
            touched,
            batch.Owners,
            ScalarSelect: null,
            AllowDatabaseTypes: _allowDatabaseTypes,
            Scope: Scope
        );

    /// <summary>Gives each other owner's bag its rows, empty when it has none, then the touched owner its own.</summary>
    private List<TChild> Distribute(List<TChild>[] rows, Batch batch)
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

    private PersistentBag<TChild> BagOf(object owner) => (PersistentBag<TChild>)_field.Read(owner)!;

    internal override LazyInitializationException Evicted(object owner) =>
        LazyInitializationException.Evicted(
            typeof(TChild),
            Collection,
            _ownerKey.Identify(owner),
            OwnerType
        );

    private LazyInitializationException Disposed(object owner) =>
        new(typeof(TChild), Collection, _ownerKey.Identify(owner), OwnerType);

    private readonly record struct Batch(List<object> Owners, int NextMark);
}
