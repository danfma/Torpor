using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The detached loader placed in every collection bag hydrated by an
/// <see cref="IStatelessSession"/> (ADR-0033, Decision 5): <see cref="IsLoadedBy"/> answers
/// <see langword="false"/> so an <see cref="ISession"/> rebinds the bag if the owner is later
/// attached, while any read or queued <c>Add</c> throws
/// <see cref="LazyInitializationException"/> naming the stateless session.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class StatelessCollectionLoader<TChild>(
    Type ownerType,
    OneToManyEdge edge,
    ICollectionOwnerKey ownerKey
) : CollectionLoader<TChild>(ownerType, edge.Collection, edge.Cascade, edge.OptimisticLock)
    where TChild : class
{
    internal override bool IsLoadedBy(object session) => false;

    internal override void ThrowIfDisconnected(object owner) => throw Stateless(owner);

    internal override List<TChild> Load(object owner) => throw Stateless(owner);

    internal override ValueTask<List<TChild>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    ) => ValueTask.FromException<List<TChild>>(Stateless(owner));

    private LazyInitializationException Stateless(object owner) =>
        LazyInitializationException.Stateless(
            typeof(TChild),
            Collection,
            ownerKey.Identify(owner),
            OwnerType
        );
}
