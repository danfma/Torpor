namespace Torpor.Benchmarks.Joins;

/// <summary>One join row to write, as the numbers of its owner and of its target.</summary>
internal readonly record struct Link(int Owner, int Target);
