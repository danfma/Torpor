using System;
using Torpor.Layout;

namespace Torpor.Mapping;

/// <summary>
/// What a collection does to its members when the session flushes (ADR-0009, Decision 5), after
/// mapping-by-code's <c>Cascade</c>. Torpor cascades at the flush, never at the call, because
/// <c>Delete</c> performs no I/O.
/// </summary>
[Flags]
public enum Cascade
{
    /// <summary>Nothing cascades: the domain adds and deletes members by hand. The default.</summary>
    None = 0,

    /// <summary>
    /// A member of a modified collection that the session does not track is added, so its row is
    /// inserted at the flush (NHibernate's <c>save-update</c> for <c>Add</c>).
    /// </summary>
    Persist = CascadeFlags.Persist,

    /// <summary>
    /// Deleting the owner deletes its members: an uninitialized collection is loaded first, and the
    /// members are deleted before the owner.
    /// </summary>
    Remove = CascadeFlags.Remove,

    /// <summary>
    /// A member removed from the collection since it was loaded or last flushed is deleted
    /// (NHibernate's <c>delete-orphan</c>). Independent of <see cref="Persist"/> and <see cref="Remove"/>.
    /// </summary>
    DeleteOrphans = CascadeFlags.DeleteOrphans,

    /// <summary><see cref="Persist"/> and <see cref="Remove"/>; add <see cref="DeleteOrphans"/> for <c>all-delete-orphan</c>.</summary>
    All = Persist | Remove,
}
