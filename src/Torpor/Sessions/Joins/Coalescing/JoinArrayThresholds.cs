namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// From how many links of one join table a flush writes them with one command (ADR-0035, Slice 5).
/// </summary>
internal static class JoinArrayThresholds
{
    /// <summary>
    /// Deletes. Through the flush, one statement is slower than a command per link at 5 rows (+12%
    /// to +17%) and, with a composite key, at 6 (+5%); at 7 no key shape measured is slower, and at 8
    /// all are faster (-9% to -12%; ADR-0035, Slice 5).
    /// </summary>
    public const int Delete = 7;

    /// <summary>
    /// Inserts. Through the flush, one statement is faster from 10 rows with every key shape
    /// measured (-16% to -23% at 10, -64% to -67% at 100; ADR-0035, Slice 5). Smaller sizes were not
    /// measured through the flush; by hand, 5 rows were not distinguishable (benchmark note 0025).
    /// </summary>
    public const int Insert = 10;

    /// <summary>
    /// The fewest links for which a supplied connection not yet asked about arrays is asked. Asking
    /// takes two refused commands on each new connection, which a flush of few links does not earn
    /// back (benchmark note 0025, "Connections the application supplies").
    /// </summary>
    public const int WorthAsking = 50;
}
