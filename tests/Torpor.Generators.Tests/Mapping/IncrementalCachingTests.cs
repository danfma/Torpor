using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Mapping;

public sealed class IncrementalCachingTests
{
    [Test]
    public async Task UnrelatedFileDoesNotModifyMapping()
    {
        // A new file changes the compilation, so the semantic transform may re-run (Unchanged)
        // or be skipped (Cached); either way the mapping must not be Modified or New.
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var reasons = MappingReasonsAfterEdit(compilation, edited);

        var reused = reasons.All(reason =>
            reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert.That(reasons.Count).IsEqualTo(1);
        await Assert.That(reused).IsTrue();
    }

    [Test]
    public async Task TriviaEditInMappingFileKeepsModelUnchanged()
    {
        // Editing the mapping's own file makes Roslyn re-run the transform for it; the model must
        // compare equal, which fails if it holds syntax nodes, symbols or locations. (An edit in
        // another file does not catch that: the mapping's tree instance is reused.)
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));
        var original = compilation.SyntaxTrees.Single();
        var trailingComment = new TextChange(new TextSpan(original.Length, 0), "\n// edited\n");

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(original.GetText().WithChanges(trailingComment))
        );

        var reasons = MappingReasonsAfterEdit(compilation, edited);

        await Assert
            .That(string.Join(",", reasons))
            .IsEqualTo(nameof(IncrementalStepRunReason.Unchanged));
    }

    /// <summary>Run reasons of the read step for outputs that are mappings (not filtered classes).</summary>
    private static List<IncrementalStepRunReason> MappingReasonsAfterEdit(
        Compilation original,
        Compilation edited
    ) =>
        GeneratorHarness
            .Driver()
            .RunGenerators(original)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single()
            .TrackedSteps[MappingGenerator.ReadStep]
            .SelectMany(step => step.Outputs)
            .Where(output => output.Value is not null)
            .Select(output => output.Reason)
            .ToList();
}
