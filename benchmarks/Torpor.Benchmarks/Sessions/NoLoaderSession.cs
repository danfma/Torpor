using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Benchmarks.Sessions;

/// <summary>A session the benchmarks attach loaders to and never ask to load; asking throws.</summary>
internal sealed class NoLoaderSession : ILoaderSession
{
    private const string Refusal = "The benchmarks never load through this session.";

    public bool IsDisposed => false;

    public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier => null;

    public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class => throw new NotSupportedException(Refusal);

    public void EnsureChild<TChild>(TChild child)
        where TChild : class => throw new NotSupportedException(Refusal);

    public EntityStanding StandingOf<TChild>(TChild child)
        where TChild : class => throw new NotSupportedException(Refusal);

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException(Refusal);

    public List<TChild> ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public void ThrowIfCannotLoad() => throw new NotSupportedException(Refusal);

    public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
        where TChild : class => throw new NotSupportedException(Refusal);

    public List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public ValueTask<List<TChild>> ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope,
        CancellationToken cancellationToken
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public bool OwnerHolds(object owner, object list) => throw new NotSupportedException();

    public OwningJoin<TChild> CreateJoin<TChild>()
        where TChild : class => throw new NotSupportedException();
}
