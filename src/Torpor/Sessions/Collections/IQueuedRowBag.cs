using System;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Represents an unloaded persistent collection registered in <see cref="QueuedRowRegistry"/>
/// because evicting a queued member changes what it writes: it holds a member with a database row,
/// or it is the owning side of a many-to-many and holds any member (ADR-0035).
/// </summary>
internal interface IQueuedRowBag
{
    object Owner { get; }

    Type ChildType { get; }

    void DetachFromRegistry();

    /// <summary>
    /// Removes an evicted <paramref name="member"/> from the queue: a member with a row, or, in the
    /// owning side of a many-to-many, any queued member.
    /// </summary>
    void RemoveEvictedWithRow(object member);
}

/// <summary>
/// A registered unloaded collection, indexed by the type of its members. It adds no member: it types
/// the registry's <c>Track</c> and <c>Untrack</c>, which index the bag by it.
/// </summary>
/// <typeparam name="TChild">The member entity type.</typeparam>
internal interface IQueuedRowBag<TChild> : IQueuedRowBag
    where TChild : class;
