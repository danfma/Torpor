using System;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Contexts;

/// <summary>
/// The SQL-style names a <c>[Query]</c> may call, as C# methods (ADR-0023, Decision 9). With
/// <c>using static</c>, the text of a query that uses them compiles as C#, and an editor shows
/// their signatures.
/// </summary>
/// <remarks>
/// Torpor never calls these methods, and <c>[Query]</c> does not need them: the generator reads the
/// text at build time. Each one throws.
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1707:Identifiers should not contain underscores",
    Justification = "Each method is named as the query writes the function."
)]
[SuppressMessage(
    "Style",
    "IDE1006:Naming Styles",
    Justification = "Each method is named as the query writes the function."
)]
public static class QueryFunctions
{
    /// <summary>A text in lower case.</summary>
    public static string lower(string? value) => throw OnlyInAQuery();

    /// <summary>A text in upper case.</summary>
    public static string upper(string? value) => throw OnlyInAQuery();

    /// <summary>A text without the spaces around it.</summary>
    public static string trim(string? value) => throw OnlyInAQuery();

    /// <summary>The number of characters of a text.</summary>
    public static int length(string? value) => throw OnlyInAQuery();

    /// <summary>The first of two values that is not null.</summary>
    public static T coalesce<T>(T? value, T fallback) => throw OnlyInAQuery();

    /// <summary>Whether a text starts with another, taken literally.</summary>
    public static bool starts_with(string? value, string prefix) => throw OnlyInAQuery();

    /// <summary>Whether a text matches a SQL pattern, where <c>%</c> and <c>_</c> are wildcards.</summary>
    public static bool like(string? value, string pattern) => throw OnlyInAQuery();

    private static NotSupportedException OnlyInAQuery() =>
        new("This function is a name for the text of a [Query]; it is never called.");
}
