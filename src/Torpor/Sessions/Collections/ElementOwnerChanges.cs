using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Torpor.Sessions.Collections;

/// <summary>
/// What happened to the rows of each owner of one element collection, numbered by one counter
/// (ADR-0036, Decision 2): every accepted write of a list, and every deletion or eviction of an
/// owner. A list compares the counter with the number it last saw, and asks about its owner only
/// when the counter moved. Loading a list records nothing.
/// </summary>
internal sealed class ElementOwnerChanges
{
    /// <summary>
    /// The record of the loaders that never write one, those of stateless sessions: shared, and
    /// only ever read.
    /// </summary>
    internal static readonly ElementOwnerChanges None = new();

    private ConditionalWeakTable<object, OwnerChange>? _owners;
    private int _clearedAt;

    /// <summary>Gets the number of the last change. A list that saw it is up to date.</summary>
    public int Generation { get; private set; }

    /// <summary>Records an accepted write of an owner's list.</summary>
    public void Written(object owner) => ChangeOf(owner).WrittenAt = Next();

    /// <summary>Records that the session no longer tracks an owner: it was deleted or evicted.</summary>
    public void OwnerGone(object owner) => ChangeOf(owner).RemovedAt = Next();

    /// <summary>Records, for every owner at once, that the session was cleared.</summary>
    public void SessionCleared()
    {
        _clearedAt = Next();
        _owners = null;
    }

    /// <summary>Tells what happened to an owner after the change numbered <paramref name="seen"/>.</summary>
    public ElementOwnerState Since(object owner, int seen)
    {
        if (_clearedAt > seen)
        {
            return ElementOwnerState.Removed;
        }

        if (_owners is null || !_owners.TryGetValue(owner, out var change))
        {
            return ElementOwnerState.Unchanged;
        }

        if (change.RemovedAt > seen)
        {
            return ElementOwnerState.Removed;
        }

        return change.WrittenAt > seen ? ElementOwnerState.Written : ElementOwnerState.Unchanged;
    }

    private int Next()
    {
        Debug.Assert(this != None, "The record shared by the stateless loaders is never written.");

        return ++Generation;
    }

    private OwnerChange ChangeOf(object owner) =>
        (_owners ??= new()).GetValue(owner, static _ => new OwnerChange());

    private sealed class OwnerChange
    {
        public int WrittenAt { get; set; }

        public int RemovedAt { get; set; }
    }
}
