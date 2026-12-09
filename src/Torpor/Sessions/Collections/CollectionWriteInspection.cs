using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>Inspects collection writes without loading, attaching, admitting or deleting members.</summary>
internal sealed class CollectionWriteInspection(ICascadeTrackers trackers) : ICollectionVisitor
{
    public bool HasWrites { get; private set; }

    public bool VerifiesOwnership => false;

    public bool Visits(CascadeMode mode) => mode is CascadeMode.Loaded or CascadeMode.Added;

    public CollectionCascade Enter(object owner, CascadeMode mode, ICollectionLoaders loaders) =>
        new(this, owner, mode, loaders);

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (HasWrites || !Visits(visit.Mode))
        {
            return;
        }

        var loader = visit.Loaders.Collection<TChild>(index);

        // A flush that refuses the field cannot settle it. Check before the clean fast path,
        // and never reinterpret another owner's snapshot as this owner's orphans.
        if (
            field is PersistentBag<TChild> shared && !ReferenceEquals(shared.Owner, visit.Owner)
            || field is not PersistentBag<TChild>
                && loader.KeepsSnapshot
                && visit.Mode == CascadeMode.Loaded
        )
        {
            HasWrites = true;

            return;
        }

        if (field is PersistentBag<TChild> { Modified: false })
        {
            return;
        }

        var members = field is PersistentBag<TChild> own ? own.Members : field;
        var tracker = trackers.ExistingMembersOf<TChild>();

        // ADR-0024's collection version-due check belongs here when that ADR is implemented.
        if ((loader.Cascade & Cascade.Persist) != 0)
        {
            var candidates = CollectionWriteCandidates<TChild>.NewMembers(members, tracker);

            if (candidates.Next() is not null)
            {
                HasWrites = true;

                return;
            }
        }

        if (loader.KeepsSnapshot && field is PersistentBag<TChild> bag)
        {
            var orphans = CollectionWriteCandidates<TChild>.Orphans(bag, tracker);

            HasWrites = orphans.Next() is not null;
        }
    }
}
