namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// From how many links of one join table a flush writes them with one command (ADR-0035, Slice 5).
/// </summary>
internal static class JoinArrayThresholds
{
    /// <summary>
    /// Deletes. Benchmark note 0025: one statement is slower for 1 row (+49%) and 2 rows (+9%),
    /// and faster from 5 rows (-15% at 5, -38% at 10, -79% at 1,000).
    /// </summary>
    public const int Delete = 5;

    /// <summary>
    /// Inserts. Benchmark note 0025: one statement is slower for 1 row (+23%) and 2 rows (+12%),
    /// not distinguishable at 5 and 10 with most key shapes, and faster at 100 with three of four.
    /// </summary>
    public const int Insert = 100;
}
