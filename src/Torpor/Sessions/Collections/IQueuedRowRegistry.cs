namespace Torpor.Sessions.Collections;

/// <summary>Tracks unloaded collections whose queues hold members with database rows.</summary>
internal interface IQueuedRowRegistry
{
    void Track<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class;

    void Untrack<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class;

    void RemoveEvicted<TEntity>(TEntity entity)
        where TEntity : class;

    void DetachOwnedBy(object owner);
}
