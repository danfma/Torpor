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
}

/// <summary>Typed member-removal contract for a registered unloaded collection.</summary>
/// <typeparam name="TChild">The member entity type.</typeparam>
internal interface IQueuedRowBag<in TChild> : IQueuedRowBag
    where TChild : class
{
    void RemoveEvictedWithRow(TChild member);
}
