using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Emission;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Reads every <c>ClassMapping&lt;TEntity&gt;</c> of the compilation and emits its persistence code,
/// plus one registry per assembly.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class MappingGenerator : IIncrementalGenerator
{
    /// <summary>Tracking name of the transform that reads mappings; used by caching tests.</summary>
    public const string ReadStep = "ReadMappings";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var results = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                MappingReader.Read
            )
            .WithTrackingName(ReadStep)
            .Where(static result => result is not null)
            .Select(static (result, _) => result!);

        var maps = results
            .Where(static result => result.Map is not null)
            .Select(static (result, _) => result.Map!);

        context.RegisterSourceOutput(results, Produce);

        var assemblyName = context.CompilationProvider.Select(
            static (compilation, _) => compilation.AssemblyName
        );

        context.RegisterSourceOutput(
            maps.Collect().Combine(assemblyName),
            static (production, input) =>
            {
                var (all, assembly) = input;

                if (!all.IsEmpty)
                {
                    production.AddSource(
                        MappingRegistryEmitter.HintName,
                        MappingRegistryEmitter.Emit(all, assembly)
                    );
                }
            }
        );
    }

    private static void Produce(SourceProductionContext production, MappingResult result)
    {
        foreach (var diagnostic in result.Diagnostics)
        {
            production.ReportDiagnostic(diagnostic.ToDiagnostic());
        }

        if (result.Map is { } map)
        {
            production.AddSource(PersistenceEmitter.HintName(map), PersistenceEmitter.Emit(map));
        }
    }
}
