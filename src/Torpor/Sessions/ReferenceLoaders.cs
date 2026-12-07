using System;

namespace Torpor.Sessions;

/// <summary>
/// The loaders of the lazy references of one entity type in one session (ADR-0008, Decision 3). Each
/// reference gets one <see cref="Func{TId, TTarget}"/>, created when it is first asked for and shared
/// by every entity of the session, so hydrating an entity allocates no delegate. The generated
/// persistence writes the delegate into each entity's reference field.
/// </summary>
/// <remarks>
/// A loader gets the target through the session's identity map first, then by a get-by-id. It throws
/// <see cref="LazyInitializationException"/> when the session is disposed, and
/// <see cref="ObjectNotFoundException"/> when no row exists. Part of the binary contract with
/// generated code, which breaks before 1.0 as <see cref="MappingCatalog"/> documents.
/// </remarks>
public sealed class ReferenceLoaders
{
    private readonly ILoaderSession? _session;
    private readonly Type _owner;
    private readonly object?[] _loaders;

    internal ReferenceLoaders(ILoaderSession? session, Type owner, int count)
    {
        _session = session;
        _owner = owner;
        _loaders = new object?[count];
    }

    /// <summary>Gets the loaders of an entity with no references, or a tracker with no session.</summary>
    internal static ReferenceLoaders None { get; } = new(null, typeof(object), 0);

    /// <summary>Gets the loader of one reference of the entity, creating it on first use.</summary>
    /// <typeparam name="TTarget">The target entity.</typeparam>
    /// <typeparam name="TId">The identifier of the target.</typeparam>
    /// <param name="index">The position of the reference among the entity's references, in declaration order.</param>
    /// <returns>The loader, the same instance for the whole session.</returns>
    /// <exception cref="InvalidOperationException">There is no session to load through.</exception>
    public Func<TId, TTarget?> For<TTarget, TId>(int index)
        where TTarget : class
        where TId : notnull, IEquatable<TId> =>
        _loaders[index] as Func<TId, TTarget?> ?? Create<TTarget, TId>(index);

    private Func<TId, TTarget?> Create<TTarget, TId>(int index)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var session = _session
            ?? throw new InvalidOperationException(
                "These reference loaders belong to no session: the tracker was created without one."
            );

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

        _loaders[index] = loader;

        return loader;
    }
}
