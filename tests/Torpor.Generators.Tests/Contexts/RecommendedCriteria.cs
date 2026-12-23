using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;
using Torpor.Generators.Projections;
using Torpor.Generators.Tests.Projections;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Compiles the criteria a <c>[Query]</c> diagnostic recommends: it needs the columns of the
/// mappings and the interceptor of <c>AliasToBean</c>, so both generators run at once.
/// </summary>
internal static class RecommendedCriteria
{
    /// <summary>
    /// The ids the generators report, the errors of the compilation and the generated code.
    /// </summary>
    public static (string Ids, string Errors, string Generated) Compile(params string[] sources)
    {
        var parsed = ContextHarness.Compilation(sources);

        var options = ProjectionHarness.ParseOptions;

        // Every tree of a compilation has the same features as the generated ones.
        var compilation = parsed
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(
                parsed.SyntaxTrees.Select(tree =>
                    CSharpSyntaxTree.ParseText(tree.GetText(), options, tree.FilePath)
                )
            );

        var driver = CSharpGeneratorDriver
            .Create(
                [
                    new MappingGenerator().AsSourceGenerator(),
                    new ProjectionGenerator().AsSourceGenerator(),
                ],
                parseOptions: options
            )
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var run = driver.GetRunResult();

        return (
            string.Join(",", run.Diagnostics.Select(diagnostic => diagnostic.Id)),
            ContextHarness.ErrorsOf(output),
            ProjectionHarness.GeneratedText(run)
        );
    }
}
