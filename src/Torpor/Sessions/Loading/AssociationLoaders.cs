using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loaders of the lazy associations of one entity type in one session (ADR-0008, Decision 3): the
/// one handle the generated persistence receives to wire an entity. Each many-to-one reference gets
/// one <see cref="Func{TId, TTarget}"/>, created when it is first asked for and shared by every
/// entity of the session, so hydrating an entity allocates no delegate. Each collection edge gets one
/// <see cref="CollectionLoader{TChild}"/> the same way (ADR-0009).
/// </summary>
/// <remarks>
/// <para>
/// Not thread-safe, like the session that owns it: the loaders are created and used on the thread
/// that uses the session.
/// </para>
/// <para>
/// A reference loader gets the target through the session's identity map first, then by a
/// get-by-id. It throws <see cref="LazyInitializationException"/> when the session is disposed, and
/// <see cref="ObjectNotFoundException"/> when no row exists. Part of the binary contract with
/// generated code, which breaks before 1.0 as <see cref="MappingCatalog"/> documents.
/// </para>
/// </remarks>
public sealed class AssociationLoaders : ICollectionLoaders
{
    private readonly ILoaderSession? _session;
    private readonly Type _owner;
    private readonly object?[] _references;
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
        _references = new object?[associations.ManyToOne.Length];
        _collections =
            associations.OneToMany.Length == 0 ? [] : new object?[associations.OneToMany.Length];
    }

    /// <summary>Gets whether the entity type has collection edges: the session's pass over its entities is needed.</summary>
    internal bool HasCollections => _collections.Length > 0;

    /// <summary>Gets the edges these loaders serve, against which a fetch descriptor is validated.</summary>
    internal EntityAssociations Associations => _associations;

    /// <summary>Tells the loaders which tracker holds the owners they batch over; the tracker calls it as it is created.</summary>
    internal void BindOwners(ICollectionOwners owners) => _owners = owners;

    /// <summary>Gets the loader of one many-to-one reference of the entity, creating it on first use.</summary>
    /// <typeparam name="TTarget">The target entity.</typeparam>
    /// <typeparam name="TId">The identifier of the target.</typeparam>
    /// <param name="index">The position of the reference among the entity's many-to-one edges, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no reference at <paramref name="index"/>, or its loader was created for another
    /// target or identifier type.
    /// </exception>
    public Func<TId, TTarget?> Reference<TTarget, TId>(int index)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        if (_session is not { } session || (uint)index >= (uint)_references.Length)
        {
            throw NoReference(index);
        }

        return _references[index] switch
        {
            null => Create<TTarget, TId>(session, index),
            Func<TId, TTarget?> loader => loader,
            var other => throw WrongType<TTarget, TId>(index, other),
        };
    }

    /// <summary>Gets the loader of one collection of the entity, creating it on first use (ADR-0009).</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="index">The position of the collection among the entity's one-to-many edges, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no collection at <paramref name="index"/>, or its loader was created for another child type.
    /// </exception>
    public CollectionLoader<TChild> Collection<TChild>(int index)
        where TChild : class => CollectionOf<TChild>(index);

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

    /// <summary>Creates the fetch of the collection at <paramref name="index"/> for one query call (ADR-0017).</summary>
    internal CollectionFetch Fetch<TChild>(int index)
        where TChild : class => CollectionOf<TChild>(index).Fetch();

    bool ICollectionLoaders.Holds(int index, object loader) =>
        (uint)index < (uint)_collections.Length && ReferenceEquals(_collections[index], loader);

    private SessionCollectionLoader<TChild> CreateCollection<TChild>(
        ICollectionSource session,
        CollectionSupport support,
        int index
    )
        where TChild : class
    {
        var edge = _associations.OneToMany[index];

        if (edge.Child != typeof(TChild))
        {
            throw WrongCollectionType<TChild>(index, edge.Child);
        }

        var loader = new SessionCollectionLoader<TChild>(
            session,
            _owner,
            edge,
            support,
            index,
            _owners
        );

        _collections[index] = loader;

        return loader;
    }

    private Func<TId, TTarget?> Create<TTarget, TId>(IReferenceSource session, int index)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var owner = _owner;

        Func<TId, TTarget?> loader = id =>
        {
            if (session.IsDisposed)
            {
                throw new LazyInitializationException(typeof(TTarget), id, owner);
            }

            return session.Get<TTarget, TId>(id)
                ?? throw new ObjectNotFoundException(typeof(TTarget), id);
        };

        _references[index] = loader;

        return loader;
    }

    private InvalidOperationException NoReference(int index) =>
        new(
            $"Entity '{_owner.FullName}' has no many-to-one reference at index {index}: "
                + $"it declares {_references.Length}, or these loaders belong to no session."
        );

    private InvalidOperationException WrongType<TTarget, TId>(int index, object existing) =>
        new(
            $"The many-to-one reference at index {index} of entity '{_owner.FullName}' already has a loader of type "
                + $"'{existing.GetType()}', but '{typeof(Func<TId, TTarget?>)}' was asked for: "
                + "the persistence names a different target or identifier than it did first."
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
        associations.IsEmpty ? None : new AssociationLoaders(session, owner, associations, support);
}
