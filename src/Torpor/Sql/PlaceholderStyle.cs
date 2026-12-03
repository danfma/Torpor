namespace Torpor.Sql;

/// <summary>
/// How a statement refers to its parameters. The style belongs to the driver, not to the database:
/// the same dialect renders either style.
/// </summary>
public enum PlaceholderStyle
{
    /// <summary>Positional placeholders, one-based: <c>$1</c>, <c>$2</c>, and so on.</summary>
    Positional = 0,

    /// <summary>Named placeholders, zero-based: <c>@p0</c>, <c>@p1</c>, and so on.</summary>
    Named = 1,
}
