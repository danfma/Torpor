using System;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loaders of the lazy associations of one entity type in one session (ADR-0008, Decision 3): the
/// one handle the generated persistence receives to wire an entity. Each many-to-one reference gets
/// one <see cref="Func{TId, TTarget}"/>, created when it is first asked for and shared by every
/// entity of the session, so hydrating an entity allocates no delegate. Collection loaders join this
/// handle as the collection associations arrive, without changing the persistence contract.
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
public sealed class AssociationLoaders
{
    private readonly ILoaderSession? _session;
    private readonly Type _owner;
    private readonly object?[] _references;

    private AssociationLoaders(ILoaderSession? session, Type owner, int referenceCount)
    {
        _session = session;
        _owner = owner;
        _references = new object?[referenceCount];
    }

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

    private Func<TId, TTarget?> Create<TTarget, TId>(ILoaderSession session, int index)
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

    /// <summary>Gets the loaders of an entity with no associations: asking one of them is an error.</summary>
    internal static AssociationLoaders None { get; } = new(null, typeof(object), 0);

    /// <summary>Creates the loaders of an entity type for a session.</summary>
    /// <param name="session">The session the loaders load through.</param>
    /// <param name="owner">The entity type that owns the associations, for messages.</param>
    /// <param name="associations">The associations of the entity type.</param>
    /// <returns>The loaders; <see cref="None"/> when the entity has no association.</returns>
    internal static AssociationLoaders For(
        ILoaderSession session,
        Type owner,
        EntityAssociations associations
    ) =>
        associations.IsEmpty
            ? None
            : new AssociationLoaders(session, owner, associations.ManyToOne.Length);
}
