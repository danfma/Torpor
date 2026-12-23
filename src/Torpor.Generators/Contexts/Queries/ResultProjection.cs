namespace Torpor.Generators.Contexts.Queries;

/// <summary>What a generated query reads instead of its entities, and how it takes the result.</summary>
/// <param name="Calls">The criteria calls that project, after the paging; empty for entities.</param>
/// <param name="ReadsOneFromAList">Whether exactly one value is taken from the list of rows.</param>
internal sealed record ResultProjection(string Calls, bool ReadsOneFromAList)
{
    /// <summary>A query of entities.</summary>
    public static ResultProjection None { get; } = new("", false);
}
