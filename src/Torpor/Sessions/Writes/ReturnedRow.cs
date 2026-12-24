namespace Torpor.Sessions.Writes;

/// <summary>What the result set of one write held.</summary>
/// <param name="Returned">Whether a row came back as expected.</param>
/// <param name="Version">The generated version in that row; 0 when there is none.</param>
internal readonly record struct ReturnedRow(bool Returned, uint Version);
