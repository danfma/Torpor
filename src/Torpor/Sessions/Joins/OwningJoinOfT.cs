using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins;

/// <summary>
/// The join rows of one owning edge, closed over the target's identifier by the target's tracker,
/// so nothing boxes a key. The state of each bag is held weakly, but an owner keeps the bags that
/// read or wrote its rows until a flush writes one of them, so those live as long as the owner.
/// </summary>
/// <typeparam name="TTarget">The member entity.</typeparam>
/// <typeparam name="TTargetId">The identifier of the target.</typeparam>
internal sealed class OwningJoin<TTarget, TTargetId>(
    Func<TTarget, TTargetId> identify,
    Action<TTargetId, ParameterSink> bind
) : OwningJoin<TTarget>
    where TTarget : class
    where TTargetId : notnull, IEquatable<TTargetId>
{
    private readonly ConditionalWeakTable<PersistentBag<TTarget>, JoinKeyState<TTargetId>> _states =
        new();

    // The bags of each owner that know its rows. A load adds one; only an accepted flush of one makes
    // the others stale.
    private readonly ConditionalWeakTable<object, List<PersistentBag<TTarget>>> _known = new();

    public override void EnsureFillable(PersistentBag<TTarget> bag, IList<TTarget> rows)
    {
        if (HasKept(bag))
        {
            EnsureKeptAreAmong(bag, StateOf(bag), IdsOf(rows));
        }
    }

    public override void Filling(PersistentBag<TTarget> bag, IList<TTarget> rows)
    {
        var state = StateOf(bag);
        var loaded = IdsOf(rows);

        EnsureKeptAreAmong(bag, state, loaded);
        state.Snapshot = loaded;
        state.PendingInsertIds = null;
        state.UnwrittenIds?.ExceptWith(loaded);
        Remember(bag);
    }

    // What the other lists knew of the rows is no longer to be trusted, so one of them given back
    // replaces again: the flush of this one changed them, or this one, which has no snapshot, took
    // their place as the owner's list in a promotion. An unloaded one is left as it is, with the
    // links it still has to write: it knows no rows, and loads them when read.
    private void Supersede(PersistentBag<TTarget> current)
    {
        var known = KnownOf(current.Owner);

        foreach (var other in known)
        {
            if (ReferenceEquals(other, current) || !other.IsInitialized)
            {
                continue;
            }

            _states.Remove(other);
            other.MarkSuperseded();
        }

        known.Clear();
        known.Add(current);
    }

    private void Remember(PersistentBag<TTarget> bag)
    {
        var known = KnownOf(bag.Owner);

        if (!known.Contains(bag))
        {
            known.Add(bag);
        }
    }

    private List<PersistentBag<TTarget>> KnownOf(object owner) =>
        _known.GetValue(owner, static _ => []);

    private static void EnsureKeptAreAmong(
        PersistentBag<TTarget> bag,
        JoinKeyState<TTargetId> state,
        HashSet<TTargetId> loaded
    )
    {
        if (state.PendingInsertIds is { } kept && !kept.IsSubsetOf(loaded))
        {
            throw new InvalidOperationException(
                $"The collection '{bag.Loader.Collection}' of '{bag.Loader.OwnerType.FullName}' cannot be loaded: it holds a link to a target that was evicted before it was written, which loading would hide. Flush the session, or evict the owner, first."
            );
        }
    }

    public override bool Holds(IList<TTarget> rows, TTarget member)
    {
        if (member is null)
        {
            return false;
        }

        var id = identify(member);

        foreach (var row in rows)
        {
            if (row is not null && identify(row).Equals(id))
            {
                return true;
            }
        }

        return false;
    }

    public override void Forget(PersistentBag<TTarget> bag) => _states.Remove(bag);

    public override void OwnerGone(object owner)
    {
        if (!_known.TryGetValue(owner, out var known))
        {
            return;
        }

        _known.Remove(owner);

        foreach (var bag in known)
        {
            bag.Detach();
        }
    }

    public override void Keep(PersistentBag<TTarget> bag, TTarget member) =>
        (StateOf(bag).PendingInsertIds ??= []).Add(identify(member));

    public override bool HasKept(PersistentBag<TTarget> bag) =>
        _states.TryGetValue(bag, out var state) && state.PendingInsertIds is { Count: > 0 };

    public override void Accepted(PersistentBag<TTarget> bag)
    {
        if (!_states.TryGetValue(bag, out var state) || state.Next is not { } written)
        {
            return;
        }

        // An unloaded bag knows none of the other links, so it keeps no snapshot.
        state.Snapshot = bag.IsInitialized ? written : null;
        state.PendingInsertIds = null;
        state.Next = null;

        // A flush that wrote no link leaves what the other lists read true.
        if (state.Writes)
        {
            Supersede(bag);

            return;
        }

        Remember(bag);
    }

    public override void Rebaselined(PersistentBag<TTarget> bag)
    {
        var state = StateOf(bag);
        var current = IdsOf(bag.Members);

        state.Next = null;

        if (!bag.IsInitialized)
        {
            // The links kept for evicted targets are dropped with their marks: the collection no
            // longer holds them, so adding one again is a change.
            state.PendingInsertIds = null;
            state.UnwrittenIds = current;

            return;
        }

        // A replaced list has no snapshot: it stays so, and a later change rewrites every link. The
        // promotion leaves it unmodified, so the other lists are made stale here: one given back
        // writes its links again, and so does this one after that.
        if (state.Snapshot is not { } snapshot)
        {
            Supersede(bag);

            return;
        }

        state.UnlinkedIds = new HashSet<TTargetId>(snapshot);
        state.UnlinkedIds.ExceptWith(current);
        current.ExceptWith(snapshot);
        state.UnwrittenIds = current;
    }

    public override bool IsUnwritten(PersistentBag<TTarget> bag, TTarget member) =>
        member is not null
        && _states.TryGetValue(bag, out var state)
        && state.UnwrittenIds is { } unwritten
        && unwritten.Contains(identify(member));

    public override bool Departed(PersistentBag<TTarget> bag, TTarget member)
    {
        if (
            !_states.TryGetValue(bag, out var state)
            || state.UnwrittenIds is not { Count: > 0 } unwritten
        )
        {
            return false;
        }

        var id = identify(member);

        if (!unwritten.Contains(id))
        {
            return false;
        }

        if (bag.Members is not { } members || !Holds(members, member))
        {
            unwritten.Remove(id);
        }

        return true;
    }

    public override void Arrived(PersistentBag<TTarget> bag, TTarget member)
    {
        if (_states.TryGetValue(bag, out var state) && state.UnlinkedIds is { Count: > 0 } unlinked)
        {
            unlinked.Remove(identify(member));
        }
    }

    public override bool IsLinked(PersistentBag<TTarget> bag, TTarget member) =>
        _states.TryGetValue(bag, out var state)
        && state.Snapshot?.Contains(identify(member)) == true;

    public override bool HasChanges(PersistentBag<TTarget> bag, bool ownerIsAdded)
    {
        // A bag without a state knows no rows; asking must not give it one.
        var state = _states.TryGetValue(bag, out var known)
            ? known
            : new JoinKeyState<TTargetId>(bind);

        var current = new HashSet<TTargetId>();

        if (FirstRepeated(bag, state, current, out _) || IsReplaced(bag, state, ownerIsAdded))
        {
            return true;
        }

        List<TTargetId>? inserts = null;
        List<TTargetId>? deletes = null;
        var snapshot = Compared(bag, state, ownerIsAdded);

        Diff(state, current, snapshot, ownerIsAdded, ref inserts, ref deletes);

        return inserts is not null || deletes is not null;
    }

    public override void Collect(
        PersistentBag<TTarget> bag,
        in JoinOwner owner,
        IJoinWriteRecorder writes
    )
    {
        var state = StateOf(bag);
        var current = new HashSet<TTargetId>();

        state.Next = null;
        state.Inserting?.Clear();
        state.Deleting?.Clear();

        if (FirstRepeated(bag, state, current, out var repeated))
        {
            throw new InvalidOperationException(
                $"The collection '{bag.Loader.Collection}' of '{owner.OwnerType.FullName}' holds the target with identifier '{repeated}' twice, and a join table links two rows once."
            );
        }

        var replaced = IsReplaced(bag, state, owner.IsAdded);
        var snapshot = Compared(bag, state, owner.IsAdded);

        Diff(state, current, snapshot, owner.IsAdded, ref state.Inserting, ref state.Deleting);

        var inserts = state.Inserting?.Count ?? 0;
        var deletes = state.Deleting?.Count ?? 0;

        if (replaced)
        {
            writes.DeleteByOwner(owner);
        }

        for (var position = 0; position < inserts; position++)
        {
            writes.Insert(owner, state, position);
        }

        for (var position = 0; position < deletes; position++)
        {
            writes.Delete(owner, state, position);
        }

        var next = new HashSet<TTargetId>(snapshot ?? []);

        next.UnionWith(state.Inserting ?? []);
        next.ExceptWith(state.Deleting ?? []);
        state.Next = next;
        state.Writes = replaced || inserts > 0 || deletes > 0;
    }

    // A loaded list with no snapshot replaced the one the rows were read into: every link of the
    // owner is deleted and the current ones inserted.
    private static bool IsReplaced(
        PersistentBag<TTarget> bag,
        JoinKeyState<TTargetId> state,
        bool ownerIsAdded
    ) => !ownerIsAdded && bag.IsInitialized && state.Snapshot is null;

    // The links the members are compared with; none for an added owner or a collection not loaded.
    private static HashSet<TTargetId>? Compared(
        PersistentBag<TTarget> bag,
        JoinKeyState<TTargetId> state,
        bool ownerIsAdded
    ) => ownerIsAdded || !bag.IsInitialized ? null : state.Snapshot;

    // What the bag holds against what its rows hold: the flush and the dry run both decide from it.
    private static void Diff(
        JoinKeyState<TTargetId> state,
        HashSet<TTargetId> current,
        HashSet<TTargetId>? snapshot,
        bool ownerIsAdded,
        ref List<TTargetId>? inserts,
        ref List<TTargetId>? deletes
    )
    {
        foreach (var id in current)
        {
            var unwritten = !ownerIsAdded && state.UnwrittenIds?.Contains(id) == true;

            if (!unwritten && snapshot?.Contains(id) != true)
            {
                (inserts ??= []).Add(id);
            }
        }

        if (snapshot is null)
        {
            return;
        }

        foreach (var id in snapshot)
        {
            if (!current.Contains(id) && state.UnlinkedIds?.Contains(id) != true)
            {
                (deletes ??= []).Add(id);
            }
        }
    }

    private JoinKeyState<TTargetId> StateOf(PersistentBag<TTarget> bag) =>
        _states.TryGetValue(bag, out var state) ? state : CreateState(bag);

    private JoinKeyState<TTargetId> CreateState(PersistentBag<TTarget> bag)
    {
        var state = new JoinKeyState<TTargetId>(bind);

        _states.Add(bag, state);

        return state;
    }

    private HashSet<TTargetId> IdsOf(IList<TTarget>? members)
    {
        var ids = new HashSet<TTargetId>(members?.Count ?? 0);

        if (members is not null)
        {
            foreach (var member in members)
            {
                // A null member is refused by the flush that collects it.
                if (member is not null)
                {
                    ids.Add(identify(member));
                }
            }
        }

        return ids;
    }

    /// <summary>Fills <paramref name="current"/> with the bag's targets, stopping at one held twice.</summary>
    private bool FirstRepeated(
        PersistentBag<TTarget> bag,
        JoinKeyState<TTargetId> state,
        HashSet<TTargetId> current,
        out TTargetId repeated
    )
    {
        repeated = default!;

        if (bag.Members is { } members)
        {
            foreach (var member in members)
            {
                var id = identify(member ?? throw NullMember(bag));

                if (!current.Add(id))
                {
                    repeated = id;

                    return true;
                }
            }
        }

        if (!bag.IsInitialized && state.PendingInsertIds is { } kept)
        {
            foreach (var id in kept)
            {
                if (!current.Add(id))
                {
                    repeated = id;

                    return true;
                }
            }
        }

        return false;
    }
}
