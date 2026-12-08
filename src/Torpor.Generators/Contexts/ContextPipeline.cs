using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// The session context's part of the mapping generator (design spike). It lives in the same
/// generator because it needs the mapped entities, and a generator never sees another one's output.
/// </summary>
internal static class ContextPipeline
{
    public static void Register(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<MappingResult> results
    )
    {
        var entities = results
            .Where(static result => result.Map is not null)
            .Select(static (result, _) => ContextEntity.Of(result.Map!))
            .Collect()
            .Select(static (entities, _) => EquatableArray.From(entities));

        var declarations = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                ContextReader.AggregateAttribute,
                static (node, _) =>
                    node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                ContextReader.Read
            )
            .Where(static declaration => declaration is not null)
            .Select(static (declaration, _) => declaration!);

        var outputs = declarations
            .Combine(entities)
            .Select(static (input, _) => ContextEmitter.Emit(input.Left, input.Right));

        context.RegisterSourceOutput(outputs, static (production, output) =>
            production.AddSource(output.HintName, output.Source)
        );

        var diagnosed = outputs.Where(static output => output.Diagnostics.Count > 0);

        context.RegisterSourceOutput(
            diagnosed.Combine(context.CompilationProvider),
            static (production, input) =>
            {
                var locator = new SourceLocator(input.Right);

                foreach (var diagnostic in input.Left.Diagnostics)
                {
                    production.ReportDiagnostic(diagnostic.ToDiagnostic(locator));
                }
            }
        );
    }
}
