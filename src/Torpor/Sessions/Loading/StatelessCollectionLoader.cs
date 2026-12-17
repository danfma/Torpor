using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The detached loader placed in every collection bag hydrated by an
/// <see cref="IStatelessSession"/> (ADR-0033, Decision 5): <see cref="IsLoadedBy"/> answers
/// <see langword="false"/> so an <see cref="ISession"/> rebinds the bag if the owner is later
/// attached; an unfetched bag throws <see cref="LazyInitializationException"/> on any read or
/// mutation, while a bag fetched through <see cref="Queries.Criteria.ICriteria{TEntity}.Fetch"/>
/// receives its inverse owner back-references via <see cref="LinkLoaded"/>, is initialized
/// read-only, and refuses every mutating member with <see cref="NotSupportedException"/>.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class StatelessCollectionLoader<TChild> : CollectionLoader<TChild>
    where TChild : class
{
    // Keep (_associations, _support, _index) instead of storing OneToManyEdge or unpacking its
    // fields: OneToManyEdge is a readonly record struct, so keeping it or its unpacked fields would
    // grow this one-per-session loader past 64 B and raise the stateless list allocation pins.
    private readonly EntityAssociations _associations;
    private readonly CollectionSupport _support;
    private readonly int _index;

    public StatelessCollectionLoader(
        Type ownerType,
        OneToManyEdge edge,
        EntityAssociations associations,
        CollectionSupport support,
        int index
    )
        : base(ownerType, edge.Collection, edge.Cascade, edge.OptimisticLock, readOnly: true)
    {
        if (edge.Child != typeof(TChild))
        {
            throw new ArgumentException(
                $"The collection '{edge.Collection}' of '{ownerType.FullName}' is declared for '{edge.Child}', not '{typeof(TChild)}'.",
                nameof(edge)
            );
        }

        _associations = associations;
        _support = support;
        _index = index;
    }

    internal override bool IsLoadedBy(object session) => false;

    internal override void LinkLoaded(IList<TChild> members, object owner)
    {
        var edge = _associations.OneToMany[_index];

        if (edge.OwnsKey)
        {
            return;
        }

        WriteOwner(edge.OwnerReference, members, owner);
    }

    /// <summary>Creates the stateless fetch of this edge for one criteria query call (ADR-0033, Decision 5).</summary>
    internal FetchedAssociation Fetch(ICollectionFetchSource source)
    {
        var edge = _associations.OneToMany[_index];

        return new CollectionFetch<TChild>(
            source,
            this,
            edge.Field,
            new FetchSelects(
                _support.Selects[_index],
                _support.ArraySelects[_index],
                edge.ForeignKey,
                _support.OwnerKey
            ),
            ReadMode.NoPromotion
        );
    }

    private protected override string ReadOnlyMessage(object owner) =>
        $"Cannot modify the {typeof(TChild).Name} collection '{Collection}' of {OwnerType.Name} '{_support.OwnerKey.Identify(owner)}': it was fetched by a stateless session, which never writes collection changes.";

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
            _support.OwnerKey.Identify(owner),
            OwnerType
        );
}
