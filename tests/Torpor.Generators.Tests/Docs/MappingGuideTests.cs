using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Docs;

/// <summary>Compiles the snippets the mapping guide (<c>docs/guide/mapping.md</c>) shows for hierarchies.</summary>
public sealed partial class MappingGuideTests
{
    [Test]
    public async Task TheSnippetsOfTheHierarchySectionCompile()
    {
        var snippets = SnippetsOf("Hierarchies: one table for a class and its subclasses");

        var domain = $"""
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Collections.Generic;
            using Shop.Kernel;

            namespace Shop;

            {snippets[0]}
            """;

        var mappings = $"""
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            {string.Join("\n", snippets.Skip(1))}
            """;

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var problems = driver
            .GetRunResult()
            .Diagnostics.Concat(output.GetDiagnostics())
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Select(diagnostic => diagnostic.ToString());

        await Assert.That(snippets).Count().IsEqualTo(2);
        await Assert.That(string.Join("\n", problems)).IsEmpty();
    }

    /// <summary>The C# blocks of one second-level section of the guide, in order.</summary>
    private static string[] SnippetsOf(string heading)
    {
        var guide = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Docs", "mapping.md"))
            .ReplaceLineEndings("\n");

        var section = guide
            .Split("\n## ")
            .Single(part => part.StartsWith(heading + "\n", StringComparison.Ordinal));

        return CSharpBlock().Matches(section).Select(match => match.Groups[1].Value).ToArray();
    }

    [GeneratedRegex("```csharp\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex CSharpBlock();
}
