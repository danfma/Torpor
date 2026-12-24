using System;
using Torpor.Sessions.Loading;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// How an instance enters and leaves the pending work of a unit of work through <c>Add</c> and
/// <c>Delete</c>: admitting one the session does not track, tracking the delete of one it never
/// saw, and taking back a pending insert or delete.
/// </summary>
/// <remarks>Built where it is used from what the tracker holds, and keeps no state of its own.</remarks>
internal readonly struct EntityAdmission<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
    EntityEntryTable<TEntity, TId, TSnapshot> entries,
    TOwnership ownership,
    AssociationLoaders loaders
)
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    /// <summary>
    /// Admits an instance the session does not track, before its entry exists, in the one order
    /// that keeps a refusal harmless (ADR-0013, Decision 4): ownership is checked, which writes
    /// nothing, so an entity of another tenant is refused before its bags are adopted; the loaders
    /// are attached, which can refuse the entity too (a list shared with another owner); and only
    /// then is an unset tenant filled, which refuses nothing. A refused Add or Delete therefore
    /// tracks nothing and fills nothing.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <param name="origin">How the instance reaches the session: added, or deleted unseen.</param>
    /// <param name="accepted">What the check accepts as not owned yet; it includes an unset tenant on the instance.</param>
    /// <param name="operation">The operation, for ownership diagnostics.</param>
    private void Admit(
        TEntity entity,
        EntityOrigin origin,
        TenantAssignment accepted,
        string operation
    )
    {
        ownership.Ensure(entity, accepted, operation);
        TPersistence.AttachLoaders(entity, loaders, origin);
        ownership.Fill(entity);
    }

    /// <summary>Admits an instance <c>Add</c> gave and tracks it as new.</summary>
    public void TrackAdded(TId id, TEntity entity)
    {
        // The targets it holds may be new entities that wait for their own Add (ADR-0013,
        // Decision 6); the flush ownership scan verifies them.
        Admit(
            entity,
            EntityOrigin.Added,
            TenantAssignment.AcceptUnset | TenantAssignment.AcceptPendingTargets,
            TenantOperations.Add
        );

        if (TPersistence.Shape.IsMutable)
        {
            entries.AddNew(id, entity);
        }
        else
        {
            entries.AddNewReadOnly(id, entity);
        }
    }

    /// <summary>
    /// Tracks a delete of an instance the session never loaded. The entry has no snapshot: it
    /// reaches <see cref="EntryState.Loaded"/> only through <c>MarkLoaded</c>, which captures one, so
    /// it allocates no snapshot array either.
    /// </summary>
    public void TrackUnseenRemoved(TId id, TEntity entity)
    {
        // The delete cascade reads the collections of an instance this session did not hydrate: they
        // are uninitialized, so it loads the children the database holds by the owner's key whatever
        // the domain's list held, and a bag of another session is replaced by one of this session, so
        // the cascade never loads through, or mutates, a session that is not this one.
        //
        // The caller may know only the identifier, so an unset tenant is accepted and becomes the
        // session's: the DELETE binds the session's tenant and checks the row it affected, so the
        // row of another tenant is never deleted (ADR-0013, Decision 6). A target it holds must
        // already be owned: a delete waits for no Add.
        Admit(entity, EntityOrigin.Unseen, TenantAssignment.AcceptUnset, TenantOperations.Delete);

        var index = entries.AddRemoved(id, entity);

        entries.MarkUnseen(index);

        if (!TPersistence.Shape.IsMutable)
        {
            // Every instance of a type mapped Mutable(false) is read-only, this one too once an
            // Add cancels its delete (ADR-0032, Decision 7).
            entries.MarkReadOnly(index);
        }
    }

    /// <summary>Whether a Delete of the entry only cancels an Add that was never flushed.</summary>
    public bool TakesBackPendingAdd(int index) =>
        entries.StateAt(index) == EntryState.New && !entries.IsUnseen(index);

    /// <summary>
    /// Takes back the insert of a new entry. An entry that is new only because a delete of an
    /// instance the session never saw was cancelled goes back to that delete: its row may exist.
    /// </summary>
    /// <returns><see langword="true"/> when the entry was forgotten.</returns>
    public bool ForgetOrReturnToUnseenDelete(int index, in OwnerLinks links)
    {
        if (entries.IsUnseen(index))
        {
            // Add wrapped the domain's list as an initialized bag: the delete cascade needs the
            // uninitialized one again, to load the children the database holds.
            TPersistence.AttachLoaders(entries.EntityAt(index), loaders, EntityOrigin.Unseen);
            entries.SetState(index, EntryState.Removed);

            return false;
        }

        entries.Forget(index);
        links.Clear(index);

        return true;
    }

    /// <summary>
    /// Cancels a pending delete: the entry is loaded again, or new when the session never saw the
    /// instance, so the flush inserts it and a row that still exists fails loudly.
    /// </summary>
    public void CancelDelete(int index)
    {
        if (!entries.IsUnseen(index))
        {
            entries.SetState(index, EntryState.Loaded);

            return;
        }

        // An instance the session never saw was never attached: it becomes an added entity, so its
        // collections are wrapped as Add wraps them (ADR-0009, Decision 2).
        // Attached first: a refused collection leaves the delete pending.
        TPersistence.AttachLoaders(entries.EntityAt(index), loaders, EntityOrigin.Added);
        entries.MarkNew(index);
    }
}
