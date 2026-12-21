namespace Torpor.Sessions.Collections;

/// <summary>Tracks unloaded collections whose queues hold members with database rows.</summary>
internal interface IQueuedRowRegistry
{
    void Track<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class;

    void Untrack<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class;

    void DetachOwnedBy(object owner);

    void UntrackOwnedBy(object owner);

    bool IsTrackedOwner(object owner);
}
