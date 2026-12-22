using System;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Represents an unloaded persistent collection registered in <see cref="QueuedRowRegistry"/>
/// because its queue holds at least one member with a database row.
/// </summary>
internal interface IQueuedRowBag
{
    object Owner { get; }

    Type ChildType { get; }

    void DetachFromRegistry();

    /// <summary>Removes <paramref name="member"/> from the queue if it is one of its rows.</summary>
    void RemoveEvictedWithRow(object member);
}

/// <summary>A registered unloaded collection, indexed by the type of its members.</summary>
/// <typeparam name="TChild">The member entity type.</typeparam>
internal interface IQueuedRowBag<in TChild> : IQueuedRowBag
    where TChild : class;
