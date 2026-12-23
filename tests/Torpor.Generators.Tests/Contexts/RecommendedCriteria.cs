using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Compiles the criteria a <c>[Query]</c> diagnostic recommends: it needs the columns of the
/// mappings and the interceptor of <c>AliasToBean</c>, so both generators run at once.
/// </summary>
internal static class RecommendedCriteria
{
    private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(
        LanguageVersion.Latest
    ).WithFeatures([
        new KeyValuePair<string, string>("InterceptorsNamespaces", "Torpor.Generated"),
    ]);

    /// <summary>The ids the generators report and the errors of the compilation with their code.</summary>
    public static (string Ids, string Errors) Compile(params string[] sources)
    {
        var parsed = ContextHarness.Compilation(sources);

        // Every tree of a compilation has the same features as the generated ones.
        var compilation = parsed
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(
                parsed.SyntaxTrees.Select(tree =>
                    CSharpSyntaxTree.ParseText(tree.GetText(), ParseOptions, tree.FilePath)
                )
            );

        var driver = CSharpGeneratorDriver
            .Create(
                [
                    new MappingGenerator().AsSourceGenerator(),
                    new ProjectionGenerator().AsSourceGenerator(),
                ],
                parseOptions: ParseOptions
            )
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (
            string.Join(",", driver.GetRunResult().Diagnostics.Select(diagnostic => diagnostic.Id)),
            ContextHarness.ErrorsOf(output)
        );
    }
}
