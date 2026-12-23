using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// The session of trackers built for entities with no associations: it is never asked to load,
/// because nothing is attached to it, so asking is a test error.
/// </summary>
internal sealed class NoLoaderSession : ILoaderSession
{
    public static NoLoaderSession Instance { get; } = new();

    public bool IsDisposed => false;

    public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier { get; init; }

    public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public void EnsureChild<TChild>(TChild child)
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public EntityStanding StandingOf<TChild>(TChild child)
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        throw new NotSupportedException(
            "This session loads nothing: the entity under test has no associations."
        );

    public List<TChild> ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public void ThrowIfCannotLoad() =>
        throw new NotSupportedException("This session loads no collection.");

    public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public ValueTask<List<TChild>> ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope,
        CancellationToken cancellationToken
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public bool OwnerHolds(object owner, object list) => throw new NotSupportedException();

    public OwningJoin<TChild> CreateJoin<TChild>()
        where TChild : class => throw new NotSupportedException();
}
