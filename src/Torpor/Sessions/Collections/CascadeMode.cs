namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass does with the collections of one owner, by where the owner stands (ADR-0009, Decision 5).</summary>
internal enum CascadeMode
{
    /// <summary>The owner is new or loaded: persist what was added, delete the orphans.</summary>
    Live,

    /// <summary>The owner is marked for deletion and its row may exist: delete the members, loading the collection if needed.</summary>
    Removed,

    /// <summary>The owner is new and was forgotten before its insert: cancel the inserts of the members, loading nothing.</summary>
    Forgotten,
}
