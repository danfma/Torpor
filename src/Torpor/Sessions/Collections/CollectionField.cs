using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The pure entry gate shared by collection execution and inspection.</summary>
internal static class CollectionField
{
    public static CollectionFieldState Classify<TChild>(
        in CollectionCascade visit,
        int index,
        IList<TChild> field
    )
        where TChild : class
    {
        if (field is PersistentBag<TChild> bag)
        {
            if (IsShared(bag, visit.Owner))
            {
                return CollectionFieldState.Refused;
            }

            if (visit.Mode == CascadeMode.Loaded)
            {
                return
                    !bag.Modified && bag.Members is null && visit.Loaders.Holds(index, bag.Loader)
                    ? CollectionFieldState.Untouched
                    : CollectionFieldState.Changed;
            }

            // A read-only owner's own bag that nothing changed is left alone, initialized or not:
            // the owner writes nothing, so its members are never cascaded to (ADR-0032, Decision 4).
            if (visit.Mode == CascadeMode.ReadOnly)
            {
                return bag.Modified ? CollectionFieldState.Changed : CollectionFieldState.Untouched;
            }

            return CollectionFieldState.Changed;
        }

        return
            visit.Mode is CascadeMode.Loaded or CascadeMode.Removed
            && visit.Loaders.Collection<TChild>(index).KeepsSnapshot
            ? CollectionFieldState.Refused
            : CollectionFieldState.Changed;
    }

    public static bool IsShared<TChild>(PersistentBag<TChild> bag, object owner)
        where TChild : class => !ReferenceEquals(bag.Owner, owner);
}
