using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>What a lazy collection needs of its session: to know it is disposed, and to read the children of an owner.</summary>
internal interface ICollectionSource
{
    /// <summary>Gets whether the session was disposed.</summary>
    bool IsDisposed { get; }

    /// <summary>Verifies the tenant ownership of a member queued on a collection that is about to load.</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="child">The queued member.</param>
    void EnsureChild<TChild>(TChild child)
        where TChild : class;

    /// <summary>Tells where a member stands with the session: untracked, new, loaded or marked for deletion.</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="child">The member.</param>
    /// <returns>The standing of the member.</returns>
    EntityStanding StandingOf<TChild>(TChild child)
        where TChild : class;

    /// <summary>Finds or creates the tracker of a child of a key-owning collection (ADR-0019), as the port that links it to its owner.</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <returns>The tracker's owner links.</returns>
    IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class;

    /// <summary>Throws what a load would throw first: a session that cannot be used, or a statement that is reading.</summary>
    void ThrowIfCannotLoad();

    /// <summary>
    /// Selects the children of several owners in one statement keyed by an array (ADR-0017): one list
    /// per owner, the touched owner's first, each without the children the session marked for deletion.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="request">The owners and the select.</param>
    /// <returns>The children of each owner in the order of the request's owners, tracked by the session.</returns>
    List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
        where TChild : class;

    /// <summary>Selects the children of several owners asynchronously; see <see cref="ReadChildrenBatch{TChild}"/>.</summary>
    ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    )
        where TChild : class;

    /// <summary>
    /// Selects the children of the collections a query fetches (ADR-0017, Decision 5), inside that
    /// query's call: the request's touched owner and candidates are the fetched owners, the scalar
    /// select when there is one owner. The rows stage into the call's staging, or are tracked as read
    /// inside an explicit transaction; nothing is published here.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="request">The owners and the select.</param>
    /// <param name="staging">The call's staging; <see langword="null"/> inside an explicit transaction.</param>
    /// <param name="mode">How the fetch tracks the children (ADR-0032, Decision 3).</param>
    /// <returns>The children of each owner in the order of the request's owners.</returns>
    List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class;

    /// <summary>Selects the fetched children asynchronously; see <see cref="FetchChildren{TChild}"/>.</summary>
    ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class;

    /// <summary>
    /// Selects the children of one collection by the owner's key through the tracked entity path
    /// (ADR-0009, Decision 3): without a flush, in the user's transaction if there is one, and without
    /// the children the session marked for deletion.
    /// </summary>
    /// <param name="select">The rendered select of the collection edge, bound by the owner's key.</param>
    /// <param name="ownerKey">The owner's key, as its persistence binds it.</param>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>The children, tracked by the session, in a list the caller becomes the owner of: nothing else keeps it.</returns>
    List<TChild> ReadChildren<TChild>(string select, ICollectionOwnerKey ownerKey, object owner)
        where TChild : class;

    /// <summary>Selects the children of one collection asynchronously; see <see cref="ReadChildren{TChild}"/>.</summary>
    ValueTask<List<TChild>> ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        CancellationToken cancellationToken
    )
        where TChild : class;
}
