using System;

namespace Torpor.Sessions.Loading;

/// <summary>What a lazy many-to-one reference needs of its session: to know it is disposed, and to get an entity by key.</summary>
internal interface IReferenceSource
{
    /// <summary>Gets whether the session was disposed.</summary>
    bool IsDisposed { get; }

    /// <summary>Gets an entity by key, through the identity map first, as <see cref="ISession"/> does.</summary>
    TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;
}
