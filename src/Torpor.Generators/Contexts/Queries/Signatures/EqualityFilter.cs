namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>A member of <c>&lt;Stem&gt;Columns</c> compared for equality with a parameter of the method.</summary>
internal sealed record EqualityFilter(string Column, string Parameter);
