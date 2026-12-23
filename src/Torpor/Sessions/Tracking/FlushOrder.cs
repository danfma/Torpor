using System;
using System.Collections.Generic;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The order of a flush (ADR-0007, Decision 4), in one place: the trackers of a session, placed by
/// <see cref="EntityTracker.FlushRank"/> and by creation within a rank, and the sequence of write
/// kinds the flush walks them with. Guards, inserts and updates walk the trackers forwards, so a type that
/// others reference is written first; deletes walk them backwards, so it is deleted last.
/// </summary>
/// <remarks>
/// <para>
/// The rank of a type comes from the graph of its many-to-one associations (<see cref="FlushRanks"/>):
/// a type that others reference ranks below them, so a rank orders the types that foreign keys link,
/// when they form no cycle. It orders only types: ADR-0007 states what it cannot order, such as the
/// rows of one type that reference each other.
/// </para>
/// <para>
/// Types of equal rank are never linked by a foreign key (a type that references another ranks above
/// it), so their relative order is a tie-break and not a guarantee: inserts and updates follow tracker
/// creation order and deletes follow it in reverse, which depends on which type the session touched
/// first.
/// </para>
/// <para>
/// A tracker may be placed while a flush walks the order (a converter that calls <c>Add</c> or
/// <c>Delete</c> for a type the session has not touched). The walk then reads the shifted list: the
/// new tracker's writes are written by this flush or by the next one, and no write is lost or
/// repeated, because a write is marked before it is sent and an unsent one stays pending.
/// </para>
/// </remarks>
internal sealed class FlushOrder
{
    private static readonly WriteKind[] Kinds =
    [
        WriteKind.VersionOnly,
        WriteKind.Insert,
        WriteKind.Update,
        WriteKind.JoinDeleteByOwner,
        WriteKind.JoinDelete,
        WriteKind.JoinInsert,
        WriteKind.ElementDelete,
        WriteKind.ElementInsert,
        WriteKind.Delete,
    ];

    // The walk of each set of possible writes, built once per process and indexed by the set's bits.
    // Two threads that build the same one store equal arrays, so the race is harmless.
    private static readonly WriteKind[]?[] Walks = new WriteKind[]?[1 << (Kinds.Length + 1)];

    private readonly List<EntityTracker> _trackers = [];

    private List<EntityTracker>? _collectionOwners;
    private List<EntityTracker>? _ownedChildren;
    private WriteKindSet _possibleWrites = WriteKindSet.EntityRows;
    private bool _writesElementRows;

    /// <summary>
    /// Gets the write kinds a flush has to walk: those of the entity rows, and the others that a
    /// placed tracker can write. <see cref="WalkOf"/> gives them in order.
    /// </summary>
    public WriteKindSet PossibleWrites => _possibleWrites;

    /// <summary>Gets the number of trackers.</summary>
    public int Count => _trackers.Count;

    /// <summary>Gets the number of trackers whose entity type owns collections (ADR-0009, Decision 5).</summary>
    public int CollectionOwnerCount => _collectionOwners?.Count ?? 0;

    /// <summary>Gets the number of trackers whose entity type is the child of a key-owning collection (ADR-0019).</summary>
    public int OwnedChildCount => _ownedChildren?.Count ?? 0;

    /// <summary>
    /// Gets the number of trackers to visit to settle the rows of element tables (ADR-0036): the
    /// <see cref="CollectionOwnerCount"/> when a tracked type can write such rows, and none
    /// otherwise, so a session that cannot write them pays nothing for them. Join rows are not
    /// settled by the trackers: <see cref="Joins"/> holds them.
    /// </summary>
    public int ElementWriteOwnerCount => _writesElementRows ? CollectionOwnerCount : 0;

    /// <summary>Gets whether any tracker has a database-generated version (ADR-0016), so a flush reads the versions its writes return.</summary>
    public bool HasGeneratedVersions { get; private set; }

    /// <summary>
    /// Gets the session's join writes (ADR-0035): flat lists written between the entity writes,
    /// <see langword="null"/> until a flush changes an owning many-to-many collection or deletes its owner.
    /// </summary>
    public JoinWriteSource? Joins { get; private set; }

    /// <summary>
    /// Gets the step a flush starts at when the cascade pass found no guard due, which skips the
    /// guard phase (ADR-0024): the guards are step 0 of <see cref="KindAt"/> and this is the step after
    /// them, a constant a unit test keeps in step with the kinds. It holds for the
    /// <see cref="WalkOf"/> of <see cref="PossibleWrites"/> too, because that set always has the guards.
    /// </summary>
    public const int StepAfterGuards = 1;

    /// <summary>
    /// Gets the number of write kinds there are. A flush walks <see cref="WalkOf"/>, which can leave
    /// some out; this and <see cref="KindAt"/> give the whole order.
    /// </summary>
    public static int KindCount => Kinds.Length;

    /// <summary>Places a tracker after every tracker of the same or a lower rank.</summary>
    /// <param name="tracker">The new tracker.</param>
    public void Place(EntityTracker tracker)
    {
        var position = _trackers.Count;

        while (position > 0 && _trackers[position - 1].FlushRank > tracker.FlushRank)
        {
            position--;
        }

        _trackers.Insert(position, tracker);
        HasGeneratedVersions |= tracker.HasGeneratedVersion;
        _possibleWrites |= tracker.PossibleWrites;
        _writesElementRows |= tracker.PossibleWrites.Overlaps(WriteKindSet.ElementRows);

        if (tracker.HasCollections)
        {
            (_collectionOwners ??= []).Add(tracker);
        }

        if (tracker.IsOwnedChild)
        {
            (_ownedChildren ??= []).Add(tracker);
        }
    }

    /// <summary>Gets a tracker whose entity type is the child of a key-owning collection.</summary>
    /// <param name="position">The position, below <see cref="OwnedChildCount"/>.</param>
    /// <returns>The tracker.</returns>
    public EntityTracker OwnedChildAt(int position) => _ownedChildren![position];

    /// <summary>
    /// Gets a tracker whose entity type owns collections. The cascade pass walks these by position,
    /// not with an enumerator, because the pass itself may create trackers of child types.
    /// </summary>
    /// <param name="position">The position, below <see cref="CollectionOwnerCount"/>.</param>
    /// <returns>The tracker.</returns>
    public EntityTracker CollectionOwnerAt(int position) => _collectionOwners![position];

    /// <summary>Gets the tracker a flush visits at a position, when it writes one kind.</summary>
    /// <param name="kind">The write kind.</param>
    /// <param name="position">How many trackers the walk has visited of this kind.</param>
    /// <returns>The tracker: forwards for inserts and updates, backwards for deletes.</returns>
    public EntityTracker TrackerAt(WriteKind kind, int position) =>
        _trackers[kind == WriteKind.Delete ? _trackers.Count - 1 - position : position];

    /// <summary>Enumerates the trackers without allocating, in placement order.</summary>
    /// <returns>The enumerator.</returns>
    public List<EntityTracker>.Enumerator GetEnumerator() => _trackers.GetEnumerator();

    /// <summary>Gets the session's join writes, creating them the first time.</summary>
    /// <returns>The join writes.</returns>
    public JoinWriteSource EnsureJoins() => Joins ??= new JoinWriteSource();

    /// <summary>
    /// Gets the write kind at a step of the whole order. A flush walks <see cref="WalkOf"/>, which can
    /// leave some out; <see cref="KindCount"/> and this give them all.
    /// </summary>
    /// <param name="step">The step, from zero to <see cref="KindCount"/> exclusive.</param>
    /// <returns>
    /// The write kind: owner guards first (ADR-0024), then inserts, updates, the writes of join rows
    /// (ADR-0035) and element rows (ADR-0036), and deletes.
    /// </returns>
    public static WriteKind KindAt(int step) => Kinds[step];

    /// <summary>
    /// Gets the kinds of a set in <see cref="KindAt"/> order, from an array built once and never
    /// changed. A walk asks with the set it started with, so its steps do not shift when a tracker
    /// is placed while it runs: the rows of a collection or join table are recorded by the cascade
    /// pass, which runs before the walk starts.
    /// </summary>
    /// <param name="possible">The set.</param>
    /// <returns>The kinds.</returns>
    public static WriteKind[] WalkOf(WriteKindSet possible) =>
        Walks[possible.Bits] ?? Build(possible);

    private static WriteKind[] Build(WriteKindSet possible) =>
        Walks[possible.Bits] = Array.FindAll(Kinds, possible.Contains);
}
