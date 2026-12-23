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
public class AssociationLoaders : ICollectionLoaders, IElementCollectionLoaders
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
        // The one-to-many loaders first, then the many-to-many ones.
        var count = associations.OneToMany.Length + associations.ManyToMany.Length;

        _collections = count == 0 ? [] : new object?[count];
    }

    /// <summary>Gets whether the entity type has collection edges that its collection visitor must walk.</summary>
    internal virtual bool HasCollections => _collections.Length > 0;

    internal virtual ElementCollectionWriteSource? ElementWrites => null;

    internal virtual ICollectionOwnerKey? ElementOwnerKey => null;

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
            : throw NoCollection(index);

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
            ? _associations.OneToMany.Length + index
            : throw NoCollection(index);

    private StatelessCollectionLoader<TChild> StatelessCollectionIn<TChild>(int index)
        where TChild : class
    {
        if ((uint)index >= (uint)_collections.Length || _support is not { } support)
        {
            throw NoStatelessCollection(index);
        }

        return _collections[index] switch
        {
            null => CreateStatelessCollection<TChild>(support, index),
            StatelessCollectionLoader<TChild> loader => loader,
            var other => throw WrongCollectionType<TChild>(index, other),
        };
    }

    private SessionCollectionLoader<TChild> CollectionOf<TChild>(int index)
        where TChild : class
    {
        if (
            _session is not { } session
            || _support is not { } support
            || (uint)index >= (uint)_collections.Length
        )
        {
            throw NoCollection(index);
        }

        return _collections[index] switch
        {
            null => CreateCollection<TChild>(session, support, index),
            SessionCollectionLoader<TChild> loader => loader,
            var other => throw WrongCollectionType<TChild>(index, other),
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

    /// <summary>Gets the stateless loader of the collection at <paramref name="index"/> (ADR-0033, Decision 5).</summary>
    internal StatelessCollectionLoader<TChild> StatelessCollection<TChild>(int index)
        where TChild : class
    {
        if (!IsStateless)
        {
            throw _session is not null
                ? new InvalidOperationException(
                    $"The association loaders of entity '{_owner.FullName}' belong to a tracked session, not a stateless session."
                )
                : NoCollection(index);
        }

        return StatelessCollectionIn<TChild>(index);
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

    bool ICollectionLoaders.Holds(int index, object loader) => HoldsAt(index, loader);

    bool ICollectionLoaders.HoldsManyToMany(int index, object loader) =>
        HoldsAt(_associations.OneToMany.Length + index, loader);

    private bool HoldsAt(int slot, object loader) =>
        (uint)slot < (uint)_collections.Length && ReferenceEquals(_collections[slot], loader);

    private StatelessCollectionLoader<TChild> CreateStatelessCollection<TChild>(
        CollectionSupport support,
        int index
    )
        where TChild : class
    {
        EnsureEdgeFor<TChild>(index);

        var loader = new StatelessCollectionLoader<TChild>(_owner, _associations, support, index);

        _collections[index] = loader;

        return loader;
    }

    private SessionCollectionLoader<TChild> CreateCollection<TChild>(
        ICollectionSource session,
        CollectionSupport support,
        int index
    )
        where TChild : class
    {
        var join = index - _associations.OneToMany.Length;

        var loader =
            join < 0
                ? new SessionCollectionLoader<TChild>(
                    session,
                    _owner,
                    EdgeFor<TChild>(index),
                    support,
                    index,
                    _owners
                )
                : new SessionJoinCollectionLoader<TChild>(
                    session,
                    _owner,
                    _associations.ManyToMany[join],
                    support,
                    index,
                    join,
                    _owners
                );

        _collections[index] = loader;

        return loader;
    }

    private OneToManyEdge EdgeFor<TChild>(int index)
        where TChild : class
    {
        EnsureEdgeFor<TChild>(index);

        return _associations.OneToMany[index];
    }

    private void EnsureEdgeFor<TChild>(int index)
        where TChild : class
    {
        var join = index - _associations.OneToMany.Length;

        var child =
            join < 0 ? _associations.OneToMany[index].Child : _associations.ManyToMany[join].Target;

        if (child != typeof(TChild))
        {
            throw WrongCollectionType<TChild>(index, child);
        }
    }

    private InvalidOperationException NoStatelessCollection(int index) =>
        new(
            _support is null
                ? $"The association loaders of entity '{_owner.FullName}' belong to a stateless session without collection support for index {index}."
                : $"Entity '{_owner.FullName}' has no collection at index {index}: it declares {_collections.Length}."
        );

    private InvalidOperationException NoCollection(int index) =>
        new(
            $"Entity '{_owner.FullName}' has no collection at index {index}: "
                + $"it declares {_collections.Length}, or these loaders belong to no session."
        );

    private InvalidOperationException WrongCollectionType<TChild>(int index, object existing) =>
        new(
            $"The collection at index {index} of entity '{_owner.FullName}' is declared for '{existing}', "
                + $"but '{typeof(TChild)}' was asked for: the persistence names a different child than the mapping."
        );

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

    /// <summary>
    /// Keeps element-collection storage off the base <see cref="AssociationLoaders"/> so entities
    /// without element collections pay zero extra bytes per session (ADR-0032, ADR-0036).
    /// </summary>
    private sealed class WithElements(
        ILoaderSession? session,
        Type owner,
        EntityAssociations associations,
        CollectionSupport? support
    ) : AssociationLoaders(session, owner, associations, support)
    {
        private readonly object?[] _elementCollections = new object?[
            associations.ElementCollections.Length
        ];

        private ElementCollectionWriteSource? _elementWrites;

        internal override bool HasCollections => true;

        internal override ElementCollectionWriteSource? ElementWrites => _elementWrites;

        internal override ICollectionOwnerKey? ElementOwnerKey => _support?.OwnerKey;

        internal override void AttachElementWrites(ElementCollectionWriteSource source) =>
            _elementWrites = source;

        public override ElementCollectionLoader<TElement> ElementCollection<TElement>(int index) =>
            IsStateless
                ? StatelessElementCollectionIn<TElement>(index)
                : ElementCollectionOf<TElement>(index);

        internal override FetchedAssociation FetchElement<TElement>(int index) =>
            ElementCollectionOf<TElement>(index).Fetch();

        internal override StatelessElementCollectionLoader<TElement> StatelessElementCollection<TElement>(
            int index
        )
        {
            if (!IsStateless)
            {
                throw _session is not null
                    ? new InvalidOperationException(
                        $"The association loaders of entity '{_owner.FullName}' belong to a tracked session, not a stateless session."
                    )
                    : NoElementCollection(index);
            }

            return StatelessElementCollectionIn<TElement>(index);
        }

        internal override bool HoldsElement(int index, object loader) =>
            (uint)index < (uint)_elementCollections.Length
            && ReferenceEquals(_elementCollections[index], loader);

        internal override void RemapMarks(int[] map, int count)
        {
            base.RemapMarks(map, count);

            foreach (var collection in _elementCollections)
            {
                if (collection is IBatchMark mark)
                {
                    mark.Remap(map, count);
                }
            }
        }

        internal override void ResetMarks()
        {
            base.ResetMarks();

            foreach (var collection in _elementCollections)
            {
                if (collection is IBatchMark mark)
                {
                    mark.Reset();
                }
            }
        }

        private StatelessElementCollectionLoader<TElement> StatelessElementCollectionIn<TElement>(
            int index
        )
        {
            if ((uint)index >= (uint)_elementCollections.Length || _support is not { } support)
            {
                throw NoElementCollection(index);
            }

            return _elementCollections[index] switch
            {
                null => CreateStatelessElementCollection<TElement>(support, index),
                StatelessElementCollectionLoader<TElement> loader => loader,
                var other => throw WrongElementType<TElement>(index, other),
            };
        }

        private SessionElementCollectionLoader<TElement> ElementCollectionOf<TElement>(int index)
        {
            if (
                _session is not IElementCollectionSource source
                || _support is not { } support
                || (uint)index >= (uint)_elementCollections.Length
            )
            {
                throw NoElementCollection(index);
            }

            return _elementCollections[index] switch
            {
                null => CreateElementCollection<TElement>(source, support, index),
                SessionElementCollectionLoader<TElement> loader => loader,
                var other => throw WrongElementType<TElement>(index, other),
            };
        }

        private StatelessElementCollectionLoader<TElement> CreateStatelessElementCollection<TElement>(
            CollectionSupport support,
            int index
        )
        {
            EnsureElementEdgeFor<TElement>(index);

            var loader = new StatelessElementCollectionLoader<TElement>(
                _owner,
                _associations,
                support,
                index
            );

            _elementCollections[index] = loader;

            return loader;
        }

        private SessionElementCollectionLoader<TElement> CreateElementCollection<TElement>(
            IElementCollectionSource source,
            CollectionSupport support,
            int index
        )
        {
            EnsureElementEdgeFor<TElement>(index);

            var loader = new SessionElementCollectionLoader<TElement>(
                source,
                _owner,
                _associations.ElementCollections[index],
                support,
                index,
                _owners
            );

            _elementCollections[index] = loader;

            return loader;
        }

        private void EnsureElementEdgeFor<TElement>(int index)
        {
            var edge = _associations.ElementCollections[index];

            if (edge.ElementType != typeof(TElement))
            {
                throw WrongElementType<TElement>(index, edge.ElementType);
            }
        }

        private InvalidOperationException WrongElementType<TElement>(int index, object existing) =>
            new(
                $"The element collection at index {index} of entity '{_owner.FullName}' is declared for '{existing}', "
                    + $"but '{typeof(TElement)}' was asked for: the persistence names a different element type than the mapping."
            );
    }
}
