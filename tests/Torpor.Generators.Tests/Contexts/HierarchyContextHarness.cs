using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>Runs the mapping generator over the payment hierarchy and the given context files.</summary>
internal static class HierarchyContextHarness
{
    private static readonly Lazy<MetadataReference> Domain = new(() =>
        GeneratorHarness.CompileReferenceAssembly(HierarchyContextSources.Domain)
    );

    public static CSharpCompilation Compilation(string mappings, string context) =>
        GeneratorHarness.CompilationAgainst(Domain.Value, mappings, context);

    public static ContextRun Run(
        string wallet,
        string context,
        string moreMappings = "",
        string card = "",
        string wire = "",
        string root = ""
    )
    {
        var compilation = Compilation(
            HierarchyContextSources.MappingsWith(wallet, card, wire, root) + "\n" + moreMappings,
            context
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var delivered);

        var run = driver.GetRunResult();

        if (run.Results.Single().Exception is { } exception)
        {
            throw new InvalidOperationException("The generator threw.", exception);
        }

        return new ContextRun(run, output, delivered);
    }

    public static string Ids(ContextRun run) =>
        string.Join(",", run.Run.Diagnostics.Select(diagnostic => diagnostic.Id));

    /// <summary>The generated text of one repository class of the context, up to the next one.</summary>
    public static string RepositoryOf(ContextRun run, string context, string repository)
    {
        var source = ContextHarness.ContextSourceOf(run.Run, context);
        var start = source.IndexOf($"class {repository}\n", StringComparison.Ordinal);

        if (start < 0)
        {
            throw new InvalidOperationException($"'{context}' has no class '{repository}'.");
        }

        var next = source.IndexOf("sealed partial class ", start, StringComparison.Ordinal);

        return next < 0 ? source[start..] : source[start..next];
    }
}
