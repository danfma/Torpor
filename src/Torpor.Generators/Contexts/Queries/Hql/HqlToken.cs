namespace Torpor.Generators.Contexts.Queries.Hql;

/// <summary>A token of the HQL subset, with its position in the query text.</summary>
internal readonly record struct HqlToken(HqlTokenKind Kind, string Text, int Position)
{
    public int End => Position + Text.Length;

    /// <summary>Whether the token is the keyword <paramref name="keyword"/>; HQL keywords ignore case.</summary>
    public bool Is(string keyword) =>
        Kind == HqlTokenKind.Identifier
        && string.Equals(Text, keyword, System.StringComparison.OrdinalIgnoreCase);
}

internal enum HqlTokenKind
{
    Identifier,
    Parameter,
    Operator,
    Dot,
    Comma,
    OpenParenthesis,
    CloseParenthesis,
    Literal,
    End,
}
