namespace Torpor.Sessions.Tracking;

/// <summary>
/// What a tracker's entry table holds, as tests read it: the one test-only seam of the tracker and
/// the session (<c>Session.FootprintOf</c>), so a test can see a compaction happen (ADR-0031,
/// Decision 6) and a type whose entries are all read-only never allocate its snapshot array
/// (ADR-0032, Decision 2). Nothing in the library reads it.
/// </summary>
/// <param name="EntrySlots">The slots of the entry table, forgotten ones included until a compaction.</param>
/// <param name="SnapshotCapacity">The length of the snapshot array, 0 while no entry needed a snapshot.</param>
internal readonly record struct TrackerFootprint(int EntrySlots, int SnapshotCapacity);
