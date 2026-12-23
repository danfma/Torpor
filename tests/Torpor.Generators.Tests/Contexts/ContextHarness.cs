using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Contexts;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Runs the mapping generator over the trading mappings and the given context declarations, with
/// the trading domain referenced as MSBuild hands it over: a reference assembly.
/// </summary>
internal static class ContextHarness
{
    private const string ContextHintSuffix = ".Context.g.cs";

    private static readonly Lazy<MetadataReference> Domain = new(() =>
        GeneratorHarness.CompileReferenceAssembly(ContextSources.Domain)
    );

    /// <summary>The mappings first, then each of <paramref name="sources"/> as a file of its own.</summary>
    public static CSharpCompilation Compilation(params string[] sources) =>
        GeneratorHarness.CompilationAgainst(Domain.Value, [ContextSources.Mappings, .. sources]);

    /// <summary>One run over other mappings than <see cref="ContextSources.Mappings"/>.</summary>
    public static (GeneratorDriverRunResult Run, Compilation Output) RunMapped(
        string mappings,
        params string[] sources
    )
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(Domain.Value, [mappings, .. sources]),
                out var output,
                out _
            );

        var run = driver.GetRunResult();

        ThrowIfTheGeneratorThrew(run.Results.Single());

        return (run, output);
    }

    /// <summary>
    /// Runs the generator once. A generator that throws gives the build CS8785 and no generated
    /// file at all, the mappings' included, so a run with an exception fails the test.
    /// </summary>
    public static ContextRun Run(params string[] sources)
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                Compilation(sources),
                out var output,
                out var delivered
            );

        var run = driver.GetRunResult();

        ThrowIfTheGeneratorThrew(run.Results.Single());

        return new ContextRun(run, output, delivered);
    }

    /// <summary>The generated source of a context, or an empty text when none was generated.</summary>
    public static string ContextSourceOf(GeneratorDriverRunResult run, string context) =>
        ContextSourceOf(run.Results.Single(), context);

    /// <summary>The generated source of a context, or an empty text when none was generated.</summary>
    public static string ContextSourceOf(GeneratorRunResult result, string context) =>
        ContextSourcesOf(result, context).SingleOrDefault() ?? "";

    /// <summary>The generated sources of every context of a name, in whatever type it is nested.</summary>
    public static List<string> ContextSourcesOf(GeneratorRunResult result, string context) =>
        [
            .. result
                .GeneratedSources.Where(source =>
                    source.HintName.EndsWith(ContextHintSuffix, StringComparison.Ordinal)
                    && NameIn(source.HintName) == context
                )
                .Select(source => source.SourceText.ToString()),
        ];

    /// <summary>The result of a second run, after <paramref name="edited"/> replaced <paramref name="original"/>.</summary>
    public static GeneratorRunResult RunAfterEdit(Compilation original, Compilation edited)
    {
        var result = GeneratorHarness
            .Driver()
            .RunGenerators(original)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single();

        ThrowIfTheGeneratorThrew(result);

        return result;
    }

    /// <summary>The compilation with the text of one of its files replaced.</summary>
    public static Compilation WithFile(Compilation compilation, int index, string text)
    {
        var original = compilation.SyntaxTrees.ElementAt(index);

        return compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(SourceText.From(text))
        );
    }

    /// <summary>
    /// The run reasons, joined by a comma, of the outputs a tracked step gave for one context; an
    /// empty text when the step never ran for it.
    /// </summary>
    public static string ReasonsOf(GeneratorRunResult result, string step, string context) =>
        result.TrackedSteps.TryGetValue(step, out var runs)
            ? string.Join(
                ",",
                runs.SelectMany(run => run.Outputs)
                    .Where(output => ContextNameOf(output.Value) == context)
                    .Select(output => output.Reason)
            )
            : "";

    /// <summary>
    /// What would fail a build of the compilation the generator produced, one per line: its errors,
    /// and the warnings inside a generated context, which a project that treats warnings as errors
    /// cannot fix.
    /// </summary>
    public static string ErrorsOf(Compilation output) =>
        string.Join(
            "\n",
            output
                .GetDiagnostics()
                .Where(diagnostic =>
                    diagnostic.Severity == DiagnosticSeverity.Error
                    || (
                        diagnostic.Severity == DiagnosticSeverity.Warning
                        && diagnostic
                            .Location.GetLineSpan()
                            .Path.EndsWith(ContextHintSuffix, StringComparison.Ordinal)
                    )
                )
        );

    /// <summary>What the generator reported for the context API: the ids from TORP0072 on.</summary>
    public static ImmutableArray<Diagnostic> Reported(params string[] sources) =>
        [
            .. Run(sources)
                .Run.Diagnostics.Where(diagnostic =>
                    string.CompareOrdinal(diagnostic.Id, "TORP0072") >= 0
                ),
        ];

    /// <summary>The text a diagnostic is reported on, read from the file its location names.</summary>
    public static string TextAt(Diagnostic diagnostic, params string[] sources)
    {
        var path = diagnostic.Location.GetLineSpan().Path;
        var tree = Compilation(sources).SyntaxTrees.Single(tree => tree.FilePath == path);

        return tree.GetText().ToString(diagnostic.Location.SourceSpan);
    }

    /// <summary>The members of a repository part, generated for the trading context: its source and the compilation it gives.</summary>
    public static (string Source, Compilation Output) RunOrderRepository(
        string members,
        params string[] sources
    )
    {
        var (run, output) = Run([
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members),
            .. sources,
        ]);

        return (ContextSourceOf(run, "TradingSession"), output);
    }

    /// <summary>
    /// The implementation generated for a method: its declaration and its body, one trimmed line
    /// each, up to the line that ends the member.
    /// </summary>
    public static string ImplementationOf(string source, string method)
    {
        var lines = source.Split('\n').Select(line => line.Trim()).ToList();

        var start = lines.FindIndex(line =>
            line.Contains($" {method}(", StringComparison.Ordinal)
            || line.Contains($" {method}<", StringComparison.Ordinal)
        );

        if (start < 0)
        {
            return "";
        }

        var body = lines.Skip(start).ToList();

        // A method with a block body ends at its brace, and any other at its semicolon.
        var end =
            body.Count > 1 && body[1] == "{"
                ? body.IndexOf("}")
                : body.FindIndex(line => line.EndsWith(';'));

        return string.Join("\n", end < 0 ? body : body.Take(end + 1));
    }

    private static string? ContextNameOf(object value) =>
        value switch
        {
            ContextDeclaration declaration => declaration.Name,
            ContextSelection selection => selection.Declaration.Name,
            ContextOutput output => NameIn(output.HintName),
            (string hintName, string) => NameIn(hintName),
            _ => null,
        };

    /// <summary>
    /// The class name in a context's hint name: <c>Shop.Persistence.Ledger-1f3a9c20.Context.g.cs</c>
    /// and <c>Shop.Persistence.Modules+Ledger-77b0e4d1.Context.g.cs</c> give <c>Ledger</c>.
    /// </summary>
    private static string NameIn(string hintName)
    {
        var qualified = hintName[..^ContextHintSuffix.Length];
        var readable = qualified[..qualified.LastIndexOf('-')];

        return readable.Split('.', '+')[^1];
    }

    private static void ThrowIfTheGeneratorThrew(GeneratorRunResult result)
    {
        if (result.Exception is { } exception)
        {
            throw new InvalidOperationException(
                $"The generator threw: {exception.GetType().Name}: {exception.Message}",
                exception
            );
        }
    }
}
