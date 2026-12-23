using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The ways a query's text is written as an attribute argument, each with what a run of the text
/// looks like in the source, so a diagnostic's location can be read back and compared.
/// </summary>
internal static class TextQueryLocations
{
    public const string Plain = "plain";
    public const string Escaped = "escaped";
    public const string Verbatim = "verbatim";
    public const string Concatenated = "concatenated";
    public const string RawLines = "raw lines";

    public static IEnumerable<string> Forms => [Plain, Escaped, Verbatim, Concatenated, RawLines];

    /// <summary>A run of a query's text as the form writes it: each space becomes what the form puts there.</summary>
    public static string Written(string form, string text) =>
        form switch
        {
            Escaped => text.Replace(" ", "\\u0020"),
            // The line ends stand in the value too, as white space the query reads past.
            Verbatim => text.Replace(" ", "\n    "),
            Concatenated => text.Replace(" ", " \" + \""),
            RawLines => text.Replace(" ", "\n        "),
            _ => text,
        };

    public static string Argument(string form, string query)
    {
        var written = Written(form, query);

        return form switch
        {
            Verbatim => $"@\"{written}\n    /* a \"\"quoted\"\" note */\"",
            RawLines => $"\"\"\"\n        {written}\n        \"\"\"",
            _ => $"\"{written}\"",
        };
    }

    public static string Method(string argument, string declaration) =>
        $"[Query({argument})]\n{declaration}";

    public static ImmutableArray<Diagnostic> Reported(string members, params string[] sources) =>
        ContextHarness.Reported([
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members),
            .. sources,
        ]);

    public static string TextAt(Diagnostic diagnostic, string members) =>
        ContextHarness.TextAt(
            diagnostic,
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

    public static string MessageOf(Diagnostic diagnostic) =>
        diagnostic.GetMessage(CultureInfo.InvariantCulture);
}
