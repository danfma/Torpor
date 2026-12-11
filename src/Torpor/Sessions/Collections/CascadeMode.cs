namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass does with the collections of one owner, by where the owner stands (ADR-0009, Decision 5).</summary>
internal enum CascadeMode
{
    /// <summary>The owner is new, so no row of its collections exists yet: persist what was added.</summary>
    Added,

    /// <summary>The owner is loaded: persist what was added, delete the orphans.</summary>
    Loaded,

    /// <summary>The owner is marked for deletion and its row may exist: delete the members, loading the collection if needed.</summary>
    Removed,

    /// <summary>The owner is new and was forgotten before its insert: cancel the inserts of the members, loading nothing.</summary>
    Forgotten,

    /// <summary>
    /// The owner is loaded read-only (ADR-0032, Decision 4): its collections are only checked, and one
    /// that was changed is refused, since nothing of a read-only owner is written.
    /// </summary>
    ReadOnly,
}
