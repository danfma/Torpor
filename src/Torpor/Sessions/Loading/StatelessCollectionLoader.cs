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
/// attached; an unfetched bag throws <see cref="LazyInitializationException"/> on any read or
/// mutation, while a bag fetched through <see cref="Queries.Criteria.ICriteria{TEntity}.Fetch"/>
/// is initialized read-only and refuses every mutating member with
/// <see cref="InvalidOperationException"/>.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class StatelessCollectionLoader<TChild>(
    Type ownerType,
    OneToManyEdge edge,
    ICollectionOwnerKey ownerKey
)
    : CollectionLoader<TChild>(
        ownerType,
        edge.Collection,
        edge.Cascade,
        edge.OptimisticLock,
        readOnly: true
    )
    where TChild : class
{
    internal override bool IsLoadedBy(object session) => false;

    internal override InvalidOperationException ReadOnly(object owner) =>
        new(
            $"Cannot modify the {typeof(TChild).Name} collection '{Collection}' of {OwnerType.Name} '{ownerKey.Identify(owner)}': it was fetched by a stateless session, which never writes collection changes."
        );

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
