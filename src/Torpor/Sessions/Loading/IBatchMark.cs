namespace Torpor.Sessions.Loading;

/// <summary>
/// The point a batching collection loader resumes its scan of owner entries from (ADR-0017,
/// Decision 3), which must follow the entry table when it compacts or clears (ADR-0031, Decision 6).
/// </summary>
internal interface IBatchMark
{
    /// <summary>Moves the mark to the entry it pointed at, or the next live one, after a compaction.</summary>
    /// <param name="map">For each former entry index, the new one, or <c>-1</c> for a forgotten entry.</param>
    /// <param name="count">The number of entries after the compaction.</param>
    void Remap(int[] map, int count);

    /// <summary>
    /// Moves the mark back to the first entry, after the session cleared; a loader that numbers
    /// what happens to its owners records that all of them are gone.
    /// </summary>
    void Reset();
}
