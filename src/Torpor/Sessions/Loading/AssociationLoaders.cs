using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loaders of the lazy collections of one entity type in one session (ADR-0009): the one handle
/// the generated persistence receives to wire an entity. Each collection edge gets one
/// <see cref="CollectionLoader{TChild}"/>, created when it is first asked for and shared by every
/// entity of the session, so hydrating an entity allocates no delegate. A many-to-one reference has
/// no loader (ADR-0022): loading it is an explicit session call.
/// </summary>
/// <remarks>
/// <para>
/// Not thread-safe, like the session that owns it: the loaders are created and used on the thread
/// that uses the session.
/// </para>
/// <para>
/// Part of the binary contract with generated code, which breaks before 1.0 as
/// <see cref="MappingCatalog"/> documents.
/// </para>
/// </remarks>
public partial class AssociationLoaders : ICollectionLoaders, IElementCollectionLoaders
{
    private readonly ILoaderSession? _session;
    private readonly Type _owner;
    private readonly object?[] _collections;
    private readonly EntityAssociations _associations;
    private readonly CollectionSupport? _support;

    private ICollectionOwners? _owners;

    private AssociationLoaders(
        ILoaderSession? session,
        Type owner,
        EntityAssociations associations,
        CollectionSupport? support
    )
    {
        _session = session;
        _owner = owner;
        _associations = associations;
        _support = support;
        var count = associations.CollectionCount;

        _collections = count == 0 ? [] : new object?[count];
    }

    /// <summary>Gets whether the entity type has collection edges that its collection visitor must walk.</summary>
    internal virtual bool HasCollections => _collections.Length > 0;

    internal virtual ElementCollectionWriteSource? ElementWrites => null;

    internal ICollectionOwnerKey? OwnerKey => _support?.OwnerKey;

    internal virtual void AttachElementWrites(ElementCollectionWriteSource source) { }

    private bool IsStateless => _session is null && !ReferenceEquals(this, None);

    /// <summary>Gets the edges these loaders serve, against which a fetch descriptor is validated.</summary>
    internal EntityAssociations Associations => _associations;

    /// <summary>Tells the loaders which tracker holds the owners they batch over; the tracker calls it as it is created.</summary>
    internal void BindOwners(ICollectionOwners owners) => _owners = owners;

    /// <summary>Gets the loader of one collection of the entity, creating it on first use (ADR-0009).</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="index">The position of the collection among the entity's one-to-many edges, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no collection at <paramref name="index"/>, or its loader was created for another child type.
    /// </exception>
    public CollectionLoader<TChild> Collection<TChild>(int index)
        where TChild : class =>
        (uint)index < (uint)_associations.OneToMany.Length
            ? LoaderAt<TChild>(index)
            : throw NoCollectionOfKind("collection", index, _associations.OneToMany.Length);

    /// <summary>Gets the loader of one many-to-many collection of the entity, creating it on first use (ADR-0035).</summary>
    /// <typeparam name="TTarget">The member entity.</typeparam>
    /// <param name="index">The position of the collection among the entity's many-to-many edges, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no collection at <paramref name="index"/>, or its loader was created for another target type.
    /// </exception>
    public CollectionLoader<TTarget> ManyToMany<TTarget>(int index)
        where TTarget : class => LoaderAt<TTarget>(JoinSlot(index));

    private CollectionLoader<TChild> LoaderAt<TChild>(int slot)
        where TChild : class =>
        IsStateless ? StatelessCollectionIn<TChild>(slot) : CollectionOf<TChild>(slot);

    private int JoinSlot(int index) =>
        (uint)index < (uint)_associations.ManyToMany.Length
            ? _associations.SlotOfJoin(index)
            : throw NoCollectionOfKind(
                "many-to-many collection",
                index,
                _associations.ManyToMany.Length
            );

    private StatelessCollectionLoader<TChild> StatelessCollectionIn<TChild>(int slot)
        where TChild : class
    {
        if ((uint)slot >= (uint)_collections.Length || _support is not { } support)
        {
            throw NoStatelessCollection(slot);
        }

        return _collections[slot] switch
        {
            null => CreateStatelessCollection<TChild>(support, slot),
            StatelessCollectionLoader<TChild> loader => loader,
            var other => throw WrongCollectionType<TChild>(slot, other),
        };
    }

    private SessionCollectionLoader<TChild> CollectionOf<TChild>(int slot)
        where TChild : class
    {
        if (
            _session is not { } session
            || _support is not { } support
            || (uint)slot >= (uint)_collections.Length
        )
        {
            throw NoCollection(slot);
        }

        return _collections[slot] switch
        {
            null => CreateCollection<TChild>(session, support, slot),
            SessionCollectionLoader<TChild> loader => loader,
            var other => throw WrongCollectionType<TChild>(slot, other),
        };
    }

    /// <summary>Creates the fetch of the collection at <paramref name="index"/> for one query call (ADR-0017), tracking in <paramref name="mode"/>.</summary>
    internal FetchedAssociation Fetch<TChild>(int index, ReadMode mode)
        where TChild : class => CollectionOf<TChild>(index).Fetch(mode);

    /// <summary>Creates the fetch of the many-to-many collection at <paramref name="index"/> for one query call, tracking in <paramref name="mode"/>.</summary>
    internal FetchedAssociation FetchManyToMany<TTarget>(int index, ReadMode mode)
        where TTarget : class => CollectionOf<TTarget>(JoinSlot(index)).Fetch(mode);

    /// <summary>Gets the stateless loader of the many-to-many collection at <paramref name="index"/>.</summary>
    internal StatelessCollectionLoader<TTarget> StatelessManyToMany<TTarget>(int index)
        where TTarget : class => StatelessCollection<TTarget>(JoinSlot(index));

    /// <summary>Gets the stateless loader of the collection at <paramref name="slot"/> (ADR-0033, Decision 5).</summary>
    internal StatelessCollectionLoader<TChild> StatelessCollection<TChild>(int slot)
        where TChild : class
    {
        if (!IsStateless)
        {
            throw _session is not null
                ? new InvalidOperationException(
                    $"The association loaders of entity '{_owner.FullName}' belong to a tracked session, not a stateless session."
                )
                : NoCollection(slot);
        }

        return StatelessCollectionIn<TChild>(slot);
    }

    /// <summary>Gets the loader of one element collection of the entity, creating it on first use (ADR-0036).</summary>
    /// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
    /// <param name="index">The position of the edge among the entity's element collections, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    public virtual ElementCollectionLoader<TElement> ElementCollection<TElement>(int index) =>
        throw NoElementCollection(index);

    internal virtual FetchedAssociation FetchElement<TElement>(int index) =>
        throw NoElementCollection(index);

    internal virtual StatelessElementCollectionLoader<TElement> StatelessElementCollection<TElement>(
        int index
    ) => throw NoElementCollection(index);

    internal virtual bool HoldsElement(int index, object loader) => false;

    bool IElementCollectionLoaders.HoldsElement(int index, object loader) =>
        HoldsElement(index, loader);

    private protected InvalidOperationException NoElementCollection(int index) =>
        new(
            $"Entity '{_owner.FullName}' has no element collection at index {index}: "
                + $"it declares {_associations.ElementCollections.Length}, or these loaders belong to no element-collection session."
        );

    /// <summary>Moves the batch marks of the collection loaders after the owners' entry table compacted (ADR-0031, Decision 6).</summary>
    /// <param name="map">For each former entry index, the new one, or <c>-1</c> for a forgotten entry.</param>
    /// <param name="count">The number of entries after the compaction.</param>
    internal virtual void RemapMarks(int[] map, int count)
    {
        foreach (var collection in _collections)
        {
            if (collection is IBatchMark mark)
            {
                mark.Remap(map, count);
            }
        }
    }

    /// <summary>Moves the batch marks of the collection loaders back to the first entry, after the session cleared.</summary>
    internal virtual void ResetMarks()
    {
        foreach (var collection in _collections)
        {
            if (collection is IBatchMark mark)
            {
                mark.Reset();
            }
        }
    }

    /// <summary>Tells the loaders that keep something about tracked entities that the session cleared.</summary>
    internal virtual void SessionCleared() { }

    bool ICollectionLoaders.Holds(int index, object loader) => HoldsAt(index, loader);

    bool ICollectionLoaders.HoldsManyToMany(int index, object loader) =>
        HoldsAt(_associations.SlotOfJoin(index), loader);

    private bool HoldsAt(int slot, object loader) =>
        (uint)slot < (uint)_collections.Length && ReferenceEquals(_collections[slot], loader);

    private StatelessCollectionLoader<TChild> CreateStatelessCollection<TChild>(
        CollectionSupport support,
        int slot
    )
        where TChild : class
    {
        EnsureEdgeFor<TChild>(slot);

        var join = _associations.JoinIndexOf(slot);

        var loader =
            join < 0
                ? new StatelessCollectionLoader<TChild>(_owner, _associations, support, slot)
                : new StatelessJoinCollectionLoader<TChild>(
                    _owner,
                    _associations,
                    support,
                    slot,
                    _associations.ManyToMany[join]
                );

        _collections[slot] = loader;

        return loader;
    }

    private SessionCollectionLoader<TChild> CreateCollection<TChild>(
        ICollectionSource session,
        CollectionSupport support,
        int slot
    )
        where TChild : class
    {
        EnsureEdgeFor<TChild>(slot);

        var join = _associations.JoinIndexOf(slot);

        var loader =
            join < 0
                ? new SessionCollectionLoader<TChild>(
                    session,
                    _owner,
                    _associations.OneToMany[slot],
                    support,
                    slot,
                    _owners
                )
                : new SessionJoinCollectionLoader<TChild>(
                    session,
                    _owner,
                    _associations.ManyToMany[join],
                    support,
                    slot,
                    join,
                    _owners
                );

        _collections[slot] = loader;

        return loader;
    }

    private void EnsureEdgeFor<TChild>(int slot)
        where TChild : class
    {
        var join = _associations.JoinIndexOf(slot);

        var child =
            join < 0 ? _associations.OneToMany[slot].Child : _associations.ManyToMany[join].Target;

        if (child != typeof(TChild))
        {
            throw WrongCollectionType<TChild>(slot, child);
        }
    }

    private InvalidOperationException NoStatelessCollection(int slot) =>
        new(
            _support is null
                ? $"The association loaders of entity '{_owner.FullName}' belong to a stateless session without collection support for the {CollectionAt(slot)}."
                : $"Entity '{_owner.FullName}' has no {CollectionAt(slot)}: it declares {_collections.Length} in all."
        );

    private InvalidOperationException NoCollectionOfKind(string kind, int index, int declared) =>
        new(
            $"Entity '{_owner.FullName}' has no {kind} at index {index}: "
                + $"it declares {declared}, or these loaders belong to no session."
        );

    private InvalidOperationException NoCollection(int slot) =>
        new(
            $"Entity '{_owner.FullName}' has no {CollectionAt(slot)}: "
                + $"it declares {_collections.Length} in all, or these loaders belong to no session."
        );

    private InvalidOperationException WrongCollectionType<TChild>(int slot, object existing) =>
        new(
            $"The {CollectionAt(slot)} of entity '{_owner.FullName}' is declared for '{existing}', "
                + $"but '{typeof(TChild)}' was asked for: the persistence names a different child than the mapping."
        );

    // A message names the edge the persistence declared, never the slot its loader takes.
    private string CollectionAt(int slot)
    {
        var join = _associations.JoinIndexOf(slot);

        return (uint)join < (uint)_associations.ManyToMany.Length
            ? $"many-to-many collection at index {join}"
            : $"collection at index {slot}";
    }

    /// <summary>Gets the loaders of an entity with no associations: asking one of them is an error.</summary>
    internal static AssociationLoaders None { get; } =
        new(null, typeof(object), EntityAssociations.None, null);

    /// <summary>Creates the loaders of an entity type for a session.</summary>
    /// <param name="session">The session the loaders load through.</param>
    /// <param name="owner">The entity type that owns the associations, for messages.</param>
    /// <param name="associations">The associations of the entity type.</param>
    /// <param name="support">What the collection loaders need; required when the entity has collection edges.</param>
    /// <returns>The loaders; <see cref="None"/> when the entity has no association.</returns>
    internal static AssociationLoaders For(
        ILoaderSession session,
        Type owner,
        EntityAssociations associations,
        CollectionSupport? support = null
    ) =>
        associations.IsEmpty ? None
        : associations.HasElementCollections
            ? new WithElements(session, owner, associations, support)
        : new AssociationLoaders(session, owner, associations, support);

    /// <summary>Creates the stateless loaders of an entity type (ADR-0033, Decision 5).</summary>
    /// <param name="owner">The entity type that owns the associations, for messages.</param>
    /// <param name="associations">The associations of the entity type.</param>
    /// <param name="support">What collection loaders and stateless collection fetches need; required when the entity has collection edges.</param>
    /// <returns>The loaders; <see cref="None"/> when the entity has no association.</returns>
    internal static AssociationLoaders Stateless(
        Type owner,
        EntityAssociations associations,
        CollectionSupport? support
    ) =>
        associations.IsEmpty ? None
        : associations.HasElementCollections
            ? new WithElements(session: null, owner, associations, support)
        : new AssociationLoaders(session: null, owner, associations, support);
}
