namespace Torpor.Sessions.Tracking;

/// <summary>
/// Where the owner guard of a tracked entry stands in a flush (ADR-0024, Decision 3): a loaded,
/// versioned owner whose collection changed has a guard to send first.
/// </summary>
internal enum VersionDue : byte
{
    /// <summary>No guard is due.</summary>
    None = 0,

    /// <summary>A membership change made the guard due; the cascade pass sets it.</summary>
    Due = 1,

    /// <summary>The flush found the guard and is writing it.</summary>
    Writing = 2,
}
