using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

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
internal class StatelessCollectionLoader<TChild> : CollectionLoader<TChild>
    where TChild : class
{
    // Keep (_associations, _support, _index) instead of storing OneToManyEdge or unpacking its
    // fields: OneToManyEdge is a readonly record struct, so keeping it or its unpacked fields would
    // grow this loader (one per collection edge read, per session) past 64 B and raise the
    // stateless list allocation pins.
    private readonly EntityAssociations _associations;
    private readonly CollectionSupport _support;
    private readonly int _index;

    public StatelessCollectionLoader(
        Type ownerType,
        EntityAssociations associations,
        CollectionSupport support,
        int index
    )
        : this(
            ownerType,
            associations,
            support,
            index,
            associations.OneToMany[index].Collection,
            associations.OneToMany[index].Cascade,
            associations.OneToMany[index].OptimisticLock
        ) { }

    private protected StatelessCollectionLoader(
        Type ownerType,
        EntityAssociations associations,
        CollectionSupport support,
        int index,
        string collection,
        Cascade cascade,
        bool optimisticLock
    )
        : base(ownerType, collection, cascade, optimisticLock, readOnly: true)
    {
        _associations = associations;
        _support = support;
        _index = index;
    }

    private protected EntityAssociations Associations => _associations;

    private protected CollectionSupport Support => _support;

    /// <summary>The position of the loader among all the collection loaders of the entity.</summary>
    private protected int Slot => _index;

    internal override bool AllowDatabaseTypes => _support.HasDatabaseTypedKeys;

    internal override bool IsLoadedBy(object session) => false;

    internal override void LinkLoaded(IList<TChild> members, object owner)
    {
        var edge = _associations.OneToMany[_index];

        if (edge.OwnsKey)
        {
            return;
        }

        edge.OwnerReference?.WriteAll(members, owner);
    }

    /// <summary>Creates the stateless fetch of this edge for one criteria query call (ADR-0033, Decision 5).</summary>
    internal FetchedAssociation Fetch(ICollectionFetchSource source)
    {
        var (field, readKey) = FieldAndReadKey();

        return new CollectionFetch<TChild>(
            source,
            this,
            field,
            new FetchSelects(
                _support.Selects[_index],
                _support.ArraySelects[_index],
                readKey,
                _support.OwnerKey
            ),
            ReadMode.NoPromotion
        );
    }

    private protected virtual (CollectionFieldReader Field, KeyColumns ReadKey) FieldAndReadKey()
    {
        var edge = _associations.OneToMany[_index];

        return (edge.Field, edge.ForeignKey);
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
