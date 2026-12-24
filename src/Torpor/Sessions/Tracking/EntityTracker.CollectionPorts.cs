using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

// What a tracker shows the collections of its entities: the owners a batch load can fill, and the
// entries a collection write is bound from. Explicit implementations over the tracker's own entries.
internal sealed partial class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : ICollectionOwners,
        ICollectionWriteHost
{
    EntityAssociations ICollectionWriteHost.Associations => TPersistence.Associations;

    EntityStatements ICollectionWriteHost.Statements => _statements;

    ICollectionOwnerKey ICollectionWriteHost.OwnerKey => _loaders.OwnerKey!;

    bool ICollectionWriteHost.IsRemovedAt(int entryIndex) =>
        IsRemoved(_entries.StateAt(entryIndex));

    bool ICollectionWriteHost.IsReadOnlyAt(int entryIndex) => ReadOnlyAt(entryIndex);

    void ICollectionWriteHost.ThrowIfIdentifierAltered(int entryIndex) =>
        ThrowIfIdentifierAltered(entryIndex);

    void ICollectionWriteHost.EnsureOwnership(int entryIndex) =>
        _ownership.Ensure(
            _entries.EntityAt(entryIndex),
            TenantAssignment.Verify,
            TenantOperations.WriteBinding
        );

    void ICollectionWriteHost.BindTenant(ParameterSink sink) => _ownership.Bind(sink);

    object ICollectionWriteHost.EntityAt(int entryIndex) => _entries.EntityAt(entryIndex);

    bool ICollectionOwners.Tracks(object owner) =>
        owner is TEntity entity
        && _entries.TryFindIndex(TPersistence.IdOf(entity), out var index)
        && ReferenceEquals(_entries.EntityAt(index), entity);

    int ICollectionOwners.Collect<TChild>(
        CollectionFieldReader field,
        CollectionLoader<TChild> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    )
    {
        var index = mark;

        for (; index < _entries.Count && owners.Count < limit; index++)
        {
            if (_entries.StateAt(index) == EntryState.Gone)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            if (
                ReferenceEquals(entity, touched)
                || !_entries.IdAt(index).Equals(TPersistence.IdOf(entity))
                || field.Read(entity) is not PersistentBag<TChild> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, loader)
                || !ReferenceEquals(bag.Owner, entity)
                || !_ownership.IsOwned(entity)
            )
            {
                continue;
            }

            owners.Add(entity);
        }

        return index;
    }

    int ICollectionOwners.CollectElements<TElement>(
        ElementCollectionEdge edge,
        ElementCollectionLoader<TElement> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    )
    {
        var index = mark;

        for (; index < _entries.Count && owners.Count < limit; index++)
        {
            if (_entries.StateAt(index) == EntryState.Gone)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            if (
                ReferenceEquals(entity, touched)
                || !_entries.IdAt(index).Equals(TPersistence.IdOf(entity))
                || edge.ReadField(entity)
                    is not PersistentElementBag<TElement> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, loader)
                || !ReferenceEquals(bag.Owner, entity)
                || !_ownership.IsOwned(entity)
            )
            {
                continue;
            }

            owners.Add(entity);
        }

        return index;
    }
}
