namespace Torpor.Generators.Contexts;

/// <summary>The source of a query that has no text of its own: a signature query.</summary>
internal sealed record NoQuerySource : QuerySource
{
    public static NoQuerySource Instance { get; } = new();
}
