using System;
using Torpor.Conversion;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;
using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The trackers of one session, one per entity type it touched, created from the catalog on first
/// use: found by entity slot, for lookup, and kept in flush order (by rank, then creation order).
/// </summary>
/// <remarks>
/// A struct with only read-only references, held in a read-only field of the session, so it adds
/// no allocation per session; every copy shares the same trackers. <c>default</c> is not usable.
/// </remarks>
internal readonly struct EntityTrackers : ICascadeTrackers
{
    private readonly CompiledCatalog _catalog;
    private readonly ILoaderSession _session;
    private readonly EntityTracker?[] _bySlot;
    private readonly FlushOrder _flushOrder;

    /// <param name="catalog">The compiled catalog the trackers are created from.</param>
    /// <param name="session">The session whose loaders the lazy associations of its entities use.</param>
    public EntityTrackers(CompiledCatalog catalog, ILoaderSession session)
    {
        _catalog = catalog;
        _session = session;
        _bySlot = new EntityTracker?[catalog.SlotCount];
        _flushOrder = new();
    }

    /// <summary>Gets the value conversions of the session factory, which native queries bind and read through.</summary>
    public ValueConversions Conversions => _catalog.Conversions;

    /// <summary>
    /// Gets whether a flush needs a cascade pass: a tracker owns collections, or one is the child of a
    /// key-owning collection (ADR-0019), whose new entries must be linked to an owner.
    /// </summary>
    public bool NeedsCascadePass =>
        _flushOrder.CollectionOwnerCount > 0 || _flushOrder.OwnedChildCount > 0;

    /// <summary>Gets whether any tracker has a database-generated version, so a flush reads the versions its writes return (ADR-0016).</summary>
    public bool HasGeneratedVersions => _flushOrder.HasGeneratedVersions;

    /// <summary>Finds or creates the tracker of an entity, checking its identifier type.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered, or is identified by another type.</exception>
    public EntityTracker<TEntity, TId> For<TEntity, TId>()
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var index = EntitySlot<TEntity>.Index;

        return Existing(index) switch
        {
            EntityTracker<TEntity, TId> tracker => tracker,
            null => CreateTracker<TEntity, TId>(index),
            _ => throw _catalog.WrongIdentifier<TEntity, TId>(),
        };
    }

    /// <summary>Finds or creates the tracker of an entity whose identifier type the caller does not know.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered.</exception>
    public EntityTracker<TEntity> For<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;

        return Existing(index) as EntityTracker<TEntity> ?? CreateTracker<TEntity>(index);
    }

    /// <summary>
    /// Finds the tracker of an entity without creating a root tracker: a type the session never
    /// touched tracks nothing. For a TPH subclass whose root tracker already exists, lazily creates
    /// and caches its <see cref="SubtypeTracker{TRoot, TSub, TId}"/> adapter without adding it to
    /// <see cref="FlushOrder"/>.
    /// </summary>
    /// <returns>The tracker, or <see langword="null"/>.</returns>
    public EntityTracker<TEntity>? ExistingFor<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;

        if (Existing(index) is EntityTracker<TEntity> tracker)
        {
            return tracker;
        }

        if (
            _catalog.TryGetSubclass(index, out var subclass)
            && Existing(subclass.RootSlot) is { } rootTracker
        )
        {
            var subtype = (EntityTracker<TEntity>)subclass.CreateSubtypeTracker(rootTracker);

            _bySlot[index] = subtype;

            return subtype;
        }

        return null;
    }

    /// <summary>Gets whether a flush holds entries in a writing state, until it accepts or rejects them (ADR-0031, Decision 5).</summary>
    public bool IsWriting
    {
        get
        {
            // Links are written from the session's lists, which no tracker holds (ADR-0035).
            if (_flushOrder.Joins?.HasWrites == true)
            {
                return true;
            }

            foreach (var tracker in _flushOrder)
            {
                if (tracker.IsWriting)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Forgets every entry of every tracker, detaching their bags, and keeps the trackers and their capacity (ADR-0031, Decision 4).</summary>
    public void Clear()
    {
        var eviction = new EntityEviction(this, cascadesMembers: false);

        foreach (var tracker in _flushOrder)
        {
            tracker.Clear(eviction);
        }
    }

    /// <summary>Compacts the entry tables that enough eviction or deletion left sparse (ADR-0031, Decision 6): one test per tracker otherwise.</summary>
    public void CompactSparse()
    {
        foreach (var tracker in _flushOrder)
        {
            tracker.CompactIfSparse();
        }
    }

    /// <summary>Gets the column maps of an entity's query results, shared by every session of the factory.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered.</exception>
    public EntityColumnMapCache ColumnMapsOf<TEntity>()
        where TEntity : class => _catalog.ColumnMapsOf<TEntity>();

    /// <summary>Starts walking the pending writes of a flush, in flush order.</summary>
    /// <returns>A cursor before the first pending write.</returns>
    public PendingWriteCursor PendingWrites() => new(_flushOrder);

    /// <summary>Tells whether a many-to-many field of an owner holds a list.</summary>
    /// <param name="owner">The owner.</param>
    /// <param name="list">The list.</param>
    /// <returns><see langword="true"/> if one of the owner's fields is the list.</returns>
    public bool OwnerHolds(object owner, object list)
    {
        for (var position = 0; position < _flushOrder.CollectionOwnerCount; position++)
        {
            if (_flushOrder.CollectionOwnerAt(position).HoldsManyToMany(owner, list))
            {
                return true;
            }
        }

        return false;
    }

    IJoinWriteRecorder ICascadeTrackers.EnsureJoins() => _flushOrder.EnsureJoins();

    /// <summary>
    /// Starts walking the pending writes of a flush whose cascade pass has run. It must run after the
    /// pass in every flush: whether a guard is due is what the pass recorded (ADR-0024).
    /// </summary>
    /// <param name="guardsDue">Whether the pass made an owner guard due; without one the guard phase is skipped.</param>
    /// <returns>A cursor before the first pending write.</returns>
    public PendingWriteCursor PendingWritesAfterCascade(bool guardsDue) =>
        guardsDue ? new(_flushOrder) : PendingWriteCursor.WithoutGuards(_flushOrder);

    /// <summary>Counts the entities every tracker tracks now, for the flush instrument (ADR-0028).</summary>
    /// <returns>The tracked entities.</returns>
    public int TrackedEntities()
    {
        var count = 0;

        foreach (var tracker in _flushOrder)
        {
            count += tracker.TrackedCount;
        }

        return count;
    }

    public void BeginFlush()
    {
        foreach (var tracker in _flushOrder)
        {
            tracker.BeginFlush();
        }
    }

    public void VerifyOwnership()
    {
        foreach (var tracker in _flushOrder)
        {
            tracker.VerifyOwnership();
        }
    }

    /// <summary>Queries all tracked ownership refusals without updating verification bookkeeping.</summary>
    public bool RefusesOwnership()
    {
        foreach (var tracker in _flushOrder)
        {
            if (tracker.RefusesOwnership())
            {
                return true;
            }
        }

        return false;
    }

    bool ICascadeTrackers.RefusesTenant<TChild>(TChild child) =>
        ExistingFor<TChild>() is { } tracker
            ? CollectionMembership.RefusesTenant(child, tracker)
            : !_catalog.HasValidMembership(child, _session);

    ICascadeMembers<TChild> ICascadeTrackers.MembersOf<TChild>() => For<TChild>();

    ICascadeMembers<TChild>? ICascadeTrackers.ExistingMembersOf<TChild>() => ExistingFor<TChild>();

    IOwnerLinks<TChild> ICascadeTrackers.OwnerLinksOf<TChild>() => For<TChild>();

    IOwnerLinks<TChild>? ICascadeTrackers.ExistingOwnerLinksOf<TChild>() => ExistingFor<TChild>();

    /// <summary>Makes due the guard of a loaded, versioned owner whose collection changed (ADR-0024).</summary>
    /// <param name="owner">The owner.</param>
    /// <returns><see langword="true"/> if a tracker has it as a loaded entity with a version.</returns>
    public bool MarkVersionDue(object owner)
    {
        for (var position = 0; position < _flushOrder.CollectionOwnerCount; position++)
        {
            if (_flushOrder.CollectionOwnerAt(position).MarkVersionDue(owner))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Forgets the owner of every new child of a key-owning collection.</summary>
    public void ResetNewOwnerLinks()
    {
        for (var position = 0; position < _flushOrder.OwnedChildCount; position++)
        {
            _flushOrder.OwnedChildAt(position).ResetNewOwnerLinks();
        }
    }

    /// <summary>Refuses a new child of a key-owning collection that no owner's collection holds, before any write.</summary>
    public void VerifyOwnerLinks()
    {
        for (var position = 0; position < _flushOrder.OwnedChildCount; position++)
        {
            _flushOrder.OwnedChildAt(position).VerifyOwnerLinks();
        }
    }

    /// <summary>Walks the collection-owning trackers until the visitor is complete.</summary>
    /// <param name="visitor">The visitor the entities hand their collections to.</param>
    public void CascadeCollections(ICollectionVisitor visitor)
    {
        // By position: a visited tracker may create trackers of child types, which join the list.
        for (
            var position = 0;
            position < _flushOrder.CollectionOwnerCount && !visitor.IsComplete;
            position++
        )
        {
            _flushOrder.CollectionOwnerAt(position).CascadeCollections(visitor);
        }
    }

    /// <summary>Walks the collection-owning trackers for the dirty check until the inspection is complete.</summary>
    /// <param name="inspection">The inspection the entities hand their collections to.</param>
    public void CascadeCollections(ICollectionInspection inspection)
    {
        for (
            var position = 0;
            position < _flushOrder.CollectionOwnerCount && !inspection.IsComplete;
            position++
        )
        {
            _flushOrder.CollectionOwnerAt(position).CascadeCollections(inspection);
        }
    }

    /// <summary>Runs the sealed write pass without inspection's stop checks.</summary>
    public void CascadeCollections(CollectionCascadePass pass)
    {
        // A cascade can append a child tracker to this same collection-owner list.
        for (var position = 0; position < _flushOrder.CollectionOwnerCount; position++)
        {
            _flushOrder.CollectionOwnerAt(position).CascadeCollections(pass);
        }
    }

    /// <summary>Tells whether the flush under way writes join rows of an owner (ADR-0035).</summary>
    public bool IsWritingLinksOf(object owner) => _flushOrder.Joins?.IsWriting(owner) == true;

    public void ResetElementWrites()
    {
        _flushOrder.Joins?.Clear();

        for (var position = 0; position < _flushOrder.ElementWriteOwnerCount; position++)
        {
            _flushOrder.CollectionOwnerAt(position).ResetElementWrites();
        }
    }

    public void AcceptElementWrites()
    {
        _flushOrder.Joins?.Clear();

        for (var position = 0; position < _flushOrder.ElementWriteOwnerCount; position++)
        {
            _flushOrder.CollectionOwnerAt(position).AcceptElementWrites();
        }
    }

    public void RejectElementWrites()
    {
        _flushOrder.Joins?.Clear();

        for (var position = 0; position < _flushOrder.ElementWriteOwnerCount; position++)
        {
            _flushOrder.CollectionOwnerAt(position).RejectElementWrites();
        }
    }

    /// <summary>Re-captures the snapshot of every entry the flush wrote, removing deleted entities from live unloaded queues.</summary>
    public void AcceptWrites(IQueuedRowRegistry? queuedRows)
    {
        foreach (var tracker in _flushOrder)
        {
            tracker.AcceptWrites(queuedRows);
        }
    }

    /// <summary>Returns every entry the failed flush wrote to the state it had before.</summary>
    public void RejectWrites()
    {
        foreach (var tracker in _flushOrder)
        {
            tracker.RejectWrites();
        }
    }

    private EntityTracker? Existing(int index) =>
        (uint)index < (uint)_bySlot.Length ? _bySlot[index] : null;

    private EntityTracker<TEntity, TId> CreateTracker<TEntity, TId>(int index)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        if (_catalog.TryGetSubclass(index, out var subclass))
        {
            if (subclass.IdType != typeof(TId))
            {
                throw subclass.WrongIdentifier(typeof(TId));
            }

            var root = EnsureRootTracker(subclass.RootSlot);
            var subtype = (EntityTracker<TEntity, TId>)subclass.CreateSubtypeTracker(root);

            _bySlot[index] = subtype;

            return subtype;
        }

        return Track(index, _catalog.CreateTracker<TEntity, TId>(_session));
    }

    private EntityTracker<TEntity> CreateTracker<TEntity>(int index)
        where TEntity : class
    {
        if (_catalog.TryGetSubclass(index, out var subclass))
        {
            var root = EnsureRootTracker(subclass.RootSlot);
            var subtype = (EntityTracker<TEntity>)subclass.CreateSubtypeTracker(root);

            _bySlot[index] = subtype;

            return subtype;
        }

        return Track(index, _catalog.CreateTracker<TEntity>(_session));
    }

    private EntityTracker EnsureRootTracker(int rootSlot) =>
        Existing(rootSlot) ?? Track(rootSlot, _catalog.CreateRootTracker(rootSlot, _session));

    /// <summary>Keeps a new tracker by slot, for lookup, and in flush order.</summary>
    private T Track<T>(int index, T tracker)
        where T : EntityTracker
    {
        _bySlot[index] = tracker;
        _flushOrder.Place(tracker);

        return tracker;
    }
}
