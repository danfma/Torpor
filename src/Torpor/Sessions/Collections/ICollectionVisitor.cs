using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The generated collection visit, either executing cascades or inspecting writes.</summary>
internal interface ICollectionVisitor
{
    /// <summary>Whether this visitor requires the tracker's ownership and identifier checks.</summary>
    bool VerifiesOwnership { get; }

    /// <summary>Whether the visitor visits owners in this state, before any validation runs.</summary>
    bool Visits(CascadeMode mode);

    CollectionCascade Enter(object owner, CascadeMode mode, ICollectionLoaders loaders);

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
