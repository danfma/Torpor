using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Detached read-only loader placed in every element bag hydrated by an
/// <see cref="IStatelessSession"/> (ADR-0036, ADR-0033 Decision 5).
/// </summary>
internal sealed class StatelessElementCollectionLoader<TElement> : ElementCollectionLoader<TElement>
{
    private readonly EntityAssociations _associations;
    private readonly CollectionSupport _support;
    private readonly int _index;

    public StatelessElementCollectionLoader(
        Type ownerType,
        EntityAssociations associations,
        CollectionSupport support,
        int index
    )
        : base(
            ownerType,
            associations.ElementCollections[index].Collection,
            associations.ElementCollections[index].OptimisticLock,
            ElementOwnerChanges.Unwritten,
            readOnly: true
        )
    {
        _associations = associations;
        _support = support;
        _index = index;
    }

    internal override bool AllowDatabaseTypes => _support.HasDatabaseTypedKeys;

    internal override bool IsLoadedBy(object session) => false;

    internal FetchedAssociation Fetch(IElementCollectionFetchSource source)
    {
        var edge = _associations.ElementCollections[_index];

        return new ElementCollectionFetch<TElement>(
            source,
            this,
            edge,
            new FetchSelects(
                _support.ElementSelects[_index],
                _support.ElementArraySelects[_index],
                edge.ForeignKey,
                _support.OwnerKey
            ),
            _support.OwnerTenant
        );
    }

    private protected override string ReadOnlyMessage(object owner) =>
        $"Cannot modify the {typeof(TElement).Name} element collection '{Collection}' of {OwnerType.Name} '{_support.OwnerKey.Identify(owner)}': it was fetched by a stateless session, which never writes collection changes.";

    internal override void ThrowIfDisconnected(object owner) => throw Stateless(owner);

    internal override LazyInitializationException Evicted(object owner) => Stateless(owner);

    internal override List<TElement> Load(object owner) => throw Stateless(owner);

    internal override ValueTask<List<TElement>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    ) => ValueTask.FromException<List<TElement>>(Stateless(owner));

    private LazyInitializationException Stateless(object owner) =>
        LazyInitializationException.Stateless(
            typeof(TElement),
            Collection,
            _support.OwnerKey.Identify(owner),
            OwnerType
        );
}
