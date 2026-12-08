using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;

namespace Torpor.Benchmarks.Sessions;

/// <summary>A session the benchmarks attach loaders to and never ask to load; asking throws.</summary>
internal sealed class NoLoaderSession : ILoaderSession
{
    private const string Refusal = "The benchmarks never load through this session.";

    public bool IsDisposed => false;

    public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier => null;

    public void EnsureChild<TChild>(TChild child)
        where TChild : class => throw new NotSupportedException(Refusal);

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException(Refusal);

    public IList<TChild> ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public void ThrowIfCannotLoad() => throw new NotSupportedException(Refusal);

    public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
        where TChild : class => throw new NotSupportedException(Refusal);

    public List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        Torpor.Sessions.Tracking.CallStaging? staging
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        Torpor.Sessions.Tracking.CallStaging? staging,
        CancellationToken cancellationToken
    )
        where TChild : class =>
        throw new NotSupportedException("This session loads no collection.");

    public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    )
        where TChild : class => throw new NotSupportedException(Refusal);

    public ValueTask<IList<TChild>> ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        CancellationToken cancellationToken
    )
        where TChild : class => throw new NotSupportedException(Refusal);
}
