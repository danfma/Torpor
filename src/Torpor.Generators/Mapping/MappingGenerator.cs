using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Emission;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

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

    /// <summary>Tracking name of the per-mapping input of the registry; used by caching tests.</summary>
    public const string RegistryEntryStep = "RegistryEntries";

    /// <summary>Tracking name of the collected registry input; used by caching tests.</summary>
    public const string RegistryStep = "Registry";

    /// <summary>Tracking name of the diagnostics paired with the compilation; used by caching tests.</summary>
    public const string DiagnosticStep = "Diagnostics";

    /// <summary>Tracking name of the entities mapped more than once (TORP0023); used by caching tests.</summary>
    public const string DuplicateStep = "DuplicateMappings";

    private const string ClassMappingName = "ClassMapping";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var results = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => IsMappingCandidate(node),
                MappingReader.Read
            )
            .WithTrackingName(ReadStep)
            .Where(static result => result is not null)
            .Select(static (result, _) => result!);

        context.RegisterSourceOutput(results, Produce);

        // Diagnostics need the compilation to find their syntax tree, so only mappings that have
        // some are combined with it; the rest never re-run on an unrelated edit.
        var diagnosed = results.Where(static result => result.Diagnostics.Count > 0);

        context.RegisterSourceOutput(
            diagnosed.Combine(context.CompilationProvider).WithTrackingName(DiagnosticStep),
            ReportDiagnostics
        );

        // The registry needs only the type names of each registration, so a field edit in a
        // mapping does not regenerate it.
        var registryEntries = results
            .Where(static result => result.Map is not null)
            .Select(static (result, _) => result.Map!.RegistryEntry)
            .WithTrackingName(RegistryEntryStep)
            .Collect()
            .Select(
                static (entries, _) =>
                    EquatableArray.From(
                        entries.OrderBy(entry => entry.Persistence, StringComparer.Ordinal)
                    )
            )
            .WithTrackingName(RegistryStep);

        // Duplicates are found where every mapping is collected, one value per duplicate mapping;
        // like other diagnostics, only those are paired with the compilation, to locate the class.
        var duplicates = registryEntries.SelectMany(
            static (entries, _) => DuplicateMapping.In(entries)
        );

        context.RegisterSourceOutput(
            duplicates.Combine(context.CompilationProvider).WithTrackingName(DuplicateStep),
            ReportDuplicates
        );

        var assemblyName = context.CompilationProvider.Select(
            static (compilation, _) => compilation.AssemblyName
        );

        context.RegisterSourceOutput(
            registryEntries.Combine(assemblyName),
            static (production, input) =>
            {
                var (entries, assembly) = input;

                if (entries.Count > 0)
                {
                    production.AddSource(
                        MappingRegistryEmitter.HintName,
                        MappingRegistryEmitter.Emit(entries, assembly)
                    );
                }
            }
        );
    }

    private static void ReportDiagnostics(
        SourceProductionContext production,
        (MappingResult Result, Compilation Compilation) input
    )
    {
        var locator = new SourceLocator(input.Compilation);

        foreach (var diagnostic in input.Result.Diagnostics)
        {
            production.ReportDiagnostic(diagnostic.ToDiagnostic(locator));
        }
    }

    private static void ReportDuplicates(
        SourceProductionContext production,
        (DuplicateMapping Duplicate, Compilation Compilation) input
    )
    {
        var (duplicate, compilation) = input;
        var mapping = compilation.Assembly.GetTypeByMetadataName(duplicate.Mapping);

        production.ReportDiagnostic(
            Diagnostic.Create(
                MappingDiagnostics.DuplicateEntityMapping,
                mapping?.Locations.FirstOrDefault() ?? Location.None,
                duplicate.Entity,
                duplicate.Mappings
            )
        );
    }

    private static void Produce(SourceProductionContext production, MappingResult result)
    {
        if (result.Map is { } map)
        {
            production.AddSource(PersistenceEmitter.HintName(map), PersistenceEmitter.Emit(map));
        }
    }

    /// <summary>
    /// A cheap syntactic filter: a class with a base type named <c>…ClassMapping</c> or
    /// <c>…ClassMapping&lt;T&gt;</c>, simple or qualified. The semantic check happens in the reader.
    /// </summary>
    private static bool IsMappingCandidate(SyntaxNode node) =>
        node is ClassDeclarationSyntax { BaseList: { } baseList }
        && baseList.Types.Any(baseType =>
            SimpleNameOf(baseType.Type) is { } name
            && name.EndsWith(ClassMappingName, StringComparison.Ordinal)
        );

    private static string? SimpleNameOf(TypeSyntax type) =>
        type switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name.Identifier.ValueText,
            _ => null,
        };
}
