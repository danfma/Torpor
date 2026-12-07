using System;
using Torpor.Sessions.Loading;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// The session of trackers built for entities with no associations: it is never asked to load,
/// because nothing is attached to it, so asking is a test error.
/// </summary>
internal sealed class NoLoaderSession : ILoaderSession
{
    public static NoLoaderSession Instance { get; } = new();

    public bool IsDisposed => false;

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        throw new NotSupportedException(
            "This session loads nothing: the entity under test has no associations."
        );
}
