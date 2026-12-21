namespace Torpor.Sessions.Collections;

/// <summary>
/// Non-generic control surface over <see cref="PersistentElementBag{TElement}"/> for write
/// materialization, acceptance, and detachment without reflection or element boxing (ADR-0036).
/// </summary>
internal interface IElementCollectionBag
{
    object Owner { get; }

    object Loader { get; }

    bool IsInitialized { get; }

    bool IsDetached { get; }

    bool Modified { get; }

    StoredRowsState StoredRows { get; }

    int LoadedCount { get; }

    void Accept(bool ownerRemoved);

    void Rebaseline();

    void Detach();
}
