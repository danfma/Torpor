namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>The statements that write many links of one join table at once (ADR-0035, Slice 5).</summary>
/// <param name="Insert">Inserts the links of the arrays.</param>
/// <param name="Delete">Deletes the links of the arrays, returning their positions.</param>
/// <param name="Columns">How many array parameters each statement takes.</param>
internal sealed record JoinArraySql(string Insert, string Delete, int Columns);
