namespace Torpor.Layout;

/// <summary>
/// The values of <c>Torpor.Mapping.EnumNaming</c> (ADR-0021, Decision 1b): what the runtime declares
/// its enum with and what <c>Torpor.Generators</c> reads a mapping's naming policy against. One
/// source, linked into both projects as a file (the generator cannot reference the runtime), so the
/// two sides cannot drift.
/// </summary>
internal static class EnumNamingValues
{
    /// <summary>The words with their first letter upper-case, joined.</summary>
    public const int PascalCase = 0;

    /// <summary>The words lower-case, joined with an underscore.</summary>
    public const int SnakeCase = 1;

    /// <summary>The words lower-case, joined with a hyphen.</summary>
    public const int KebabCase = 2;

    /// <summary>The words upper-case, joined with an underscore.</summary>
    public const int UpperSnakeCase = 3;

    /// <summary>The C# member name, unchanged.</summary>
    public const int AsDeclared = 4;
}
