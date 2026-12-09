using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The generated collection visit, either executing cascades or inspecting writes.</summary>
internal interface ICollectionVisitor
{
    /// <summary>Stops the walk when no further owners or trackers are needed.</summary>
    bool IsComplete => false;

    /// <summary>Whether the visitor visits owners in this state, before any validation runs.</summary>
    bool Visits(CascadeMode mode);

    /// <summary>The write visitor requests ownership verification; other visitors do nothing.</summary>
    void BeforeOwner(ICollectionOwnership ownership, int count) { }

    CollectionCascade Enter(object owner, CascadeMode mode, ICollectionLoaders loaders) =>
        new(this, owner, mode, loaders);

    void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>;
}
