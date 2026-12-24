using System;
using System.Collections.Generic;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Joins;

/// <summary>
/// The join rows of one owning many-to-many edge in a session (ADR-0035, Decision 2), as its bags
/// and the cascade pass see them: without the type of the target's identifier.
/// </summary>
/// <typeparam name="TTarget">The member entity.</typeparam>
internal abstract class OwningJoin<TTarget>
    where TTarget : class
{
    /// <summary>The refusal of a null member of an owning side, which no join row can name.</summary>
    public static InvalidOperationException NullMember(PersistentBag<TTarget> bag) =>
        new(
            $"The collection '{bag.Loader.Collection}' of '{bag.Loader.OwnerType.FullName}' holds a null member."
        );

    /// <summary>
    /// Records the rows a bag is about to take as the links the database holds, before the bag
    /// changes anything.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A link added before its target was evicted is not among the rows, so loading would hide it.
    /// </exception>
    public abstract void Filling(PersistentBag<TTarget> bag, IList<TTarget> rows);

    /// <summary>Throws what <see cref="Filling"/> would throw, and changes nothing.</summary>
    /// <exception cref="InvalidOperationException">
    /// A link added before its target was evicted is not among the rows.
    /// </exception>
    public abstract void EnsureFillable(PersistentBag<TTarget> bag, IList<TTarget> rows);

    /// <summary>Tells whether the rows hold a member by its identifier.</summary>
    public abstract bool Holds(IList<TTarget> rows, TTarget member);

    /// <summary>Forgets what is known of a bag that was detached.</summary>
    public abstract void Forget(PersistentBag<TTarget> bag);

    /// <summary>
    /// Detaches every list that knew the rows of an owner the session deleted or forgot, held by it
    /// or not: what it knew of them no longer says what to write.
    /// </summary>
    public abstract void OwnerGone(object owner);

    /// <summary>Keeps the link of a queued member whose instance the session evicted.</summary>
    public abstract void Keep(PersistentBag<TTarget> bag, TTarget member);

    /// <summary>Tells whether links of evicted members are still to be written.</summary>
    public abstract bool HasKept(PersistentBag<TTarget> bag);

    /// <summary>Takes what the last flush wrote as the links the database holds.</summary>
    public abstract void Accepted(PersistentBag<TTarget> bag);

    /// <summary>
    /// Takes a promoted owner's current membership as its baseline (ADR-0032, Decision 5): nothing
    /// that changed while it was read-only is written.
    /// </summary>
    public abstract void Rebaselined(PersistentBag<TTarget> bag);

    /// <summary>
    /// Records that an occurrence of a member left the bag: once the last one is gone, adding it
    /// again is a change.
    /// </summary>
    /// <returns><see langword="true"/> if no row linked the member: its leaving is no change.</returns>
    public abstract bool Departed(PersistentBag<TTarget> bag, TTarget member);

    /// <summary>Records that a member came into the bag, so removing it again is a change.</summary>
    public abstract void Arrived(PersistentBag<TTarget> bag, TTarget member);

    /// <summary>Tells whether the bag knows the rows that link its owner.</summary>
    public abstract bool HasSnapshot(PersistentBag<TTarget> bag);

    /// <summary>Tells whether the join table is known to link the member.</summary>
    public abstract bool IsLinked(PersistentBag<TTarget> bag, TTarget member);

    /// <summary>Tells whether a member was added while its owner was read-only, so no row links it.</summary>
    public abstract bool IsUnwritten(PersistentBag<TTarget> bag, TTarget member);

    /// <summary>Tells whether a flush would write or refuse something for the bag. Changes nothing.</summary>
    public abstract bool HasChanges(PersistentBag<TTarget> bag, bool ownerIsAdded);

    /// <summary>Appends the writes that make the join table hold the bag's members.</summary>
    /// <exception cref="InvalidOperationException">The bag holds a target twice.</exception>
    public abstract void Collect(
        PersistentBag<TTarget> bag,
        in JoinOwner owner,
        IJoinWriteRecorder writes
    );
}
