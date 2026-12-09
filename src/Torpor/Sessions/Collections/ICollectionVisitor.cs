using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The generated collection visit, either executing cascades or inspecting writes.</summary>
internal interface ICollectionVisitor
{
    /// <summary>Stops the walk when no further owners or trackers are needed.</summary>
    bool IsComplete => false;

    /// <summary>
    /// Tells, once the visit of one owner is over, whether a collection of it changed membership in a
    /// way that increments the owner's version (ADR-0024), and forgets it. Only an inspection answers
    /// it; the write pass records the owner itself.
    /// </summary>
    /// <returns><see langword="true"/> if the owner's version would be written.</returns>
    bool TakeMembershipChange() => false;

    /// <summary>Records that the owner just visited would be written (the inspection's answer to <see cref="TakeMembershipChange"/>).</summary>
    void FoundWrite() { }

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
