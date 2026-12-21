using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Emission;
using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The mapping's part of the generator: reads every <c>ClassMapping&lt;TEntity&gt;</c> of the
/// compilation and emits its persistence code, plus one registry per assembly.
/// </summary>
internal static class MappingPipeline
{
    /// <summary>Tracking name of the transform that reads mappings; used by caching tests.</summary>
    public const string ReadStep = "ReadMappings";

    /// <summary>Tracking name of the step that attaches subclass mappings to their roots; used by caching tests.</summary>
    public const string HierarchyStep = "ResolveHierarchies";

    /// <summary>Tracking name of orphaned subclasses routed to the cross-assembly fallback; used by caching tests.</summary>
    public const string OrphanStep = "OrphanedSubclasses";

    /// <summary>Tracking name of the step that completes the references of each mapping; used by caching tests.</summary>
    public const string ResolveStep = "ResolveReferences";

    /// <summary>Tracking name of the reference type the assembly declares; used by caching tests.</summary>
    public const string ReferenceTypeStep = "ReferenceType";

    /// <summary>Tracking name of the per-mapping input of the registry; used by caching tests.</summary>
    public const string RegistryEntryStep = "RegistryEntries";

    /// <summary>Tracking name of the collected registry input; used by caching tests.</summary>
    public const string RegistryStep = "Registry";

    /// <summary>Tracking name of the diagnostics paired with the compilation; used by caching tests.</summary>
    public const string DiagnosticStep = "Diagnostics";

    /// <summary>Tracking name of the distinct enum storages of the compilation; used by caching tests.</summary>
    public const string EnumStorageStep = "EnumStorages";

    /// <summary>Tracking name of the entities mapped more than once (TORP0023); used by caching tests.</summary>
    public const string DuplicateStep = "DuplicateMappings";

    private const string ClassMappingName = "ClassMapping";

    private const string SubclassMappingName = "SubclassMapping";

    /// <summary>
    /// Registers the outputs of the mappings and gives every mapping as it was read and completed,
    /// for a pipeline that builds on the mapped entities.
    /// </summary>
    public static IncrementalValuesProvider<MappingResult> Register(
        IncrementalGeneratorInitializationContext context
    )
    {
        var read = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => IsMappingCandidate(node),
                MappingReader.Read
            )
            .WithTrackingName(ReadStep)
            .Where(static result => result is not null)
            .Select(static (result, _) => result!);

        // Hierarchies attach SubclassMapping<TSub> entries to their nearest mapped ancestor and
        // root ClassMapping<TRoot> deterministically without touching the Compilation.
        var hierarchies = read.Collect()
            .SelectMany(static (all, _) => HierarchyResolver.ResolveAll(all).ToImmutableArray())
            .WithTrackingName(HierarchyStep);

        // Referenced-assembly lookup runs ONLY for orphaned subclasses (TORP0153 vs TORP0150).
        var orphans = hierarchies
            .Where(static result => result.OrphanAncestors.Count > 0)
            .WithTrackingName(OrphanStep);

        context.RegisterSourceOutput(
            orphans.Combine(context.CompilationProvider),
            ReportOrphanedSubclasses
        );

        // A reference needs the identifier column of its target and the graph of references, which
        // no single mapping sees: every mapped entity is collected, and each mapping is completed
        // against them (ADR-0008, Decision 1). A mapping without references passes through unchanged.
        var targets = hierarchies
            .Select(
                static (result, _) =>
                    result.Map is { } map ? map.AsTarget
                    : result.Subclass is { } sub ? sub.AsTarget
                    : null
            )
            .Where(static target => target is not null)
            .Select(static (target, _) => target!)
            .Collect()
            .Select(static (targets, _) => EquatableArray.From(targets));

        // A mapping rejected for a diagnostic of its own is still a mapped entity: the mappings that
        // reference it must not report it as missing on top of that diagnostic.
        var rejected = hierarchies
            .Where(static result => result.Map is null && result.Subclass is null)
            .Select(static (result, _) => result.EntityIdentity)
            .Collect()
            .Select(static (identities, _) => EquatableArray.From(identities));

        var entities = targets
            .Combine(rejected)
            .Select(static (input, _) => new MappedEntities(input.Left, input.Right));

        // The reference type is the assembly's, read from the compilation apart from the mappings, so an
        // edit of its declaration alone re-runs the resolution of the mappings that use it (ADR-0022).
        var referenceType = context
            .CompilationProvider.Select(static (compilation, _) => ReferenceTypes.Find(compilation))
            .WithTrackingName(ReferenceTypeStep);

        // The mappings need what the type is, not where it is declared: moving the attribute re-runs none of them.
        var referenceTypeInUse = referenceType.Select(
            static (model, _) => model with { Problem = null, Declaration = null }
        );

        var results = hierarchies
            .Combine(entities)
            .Combine(referenceTypeInUse)
            .Select(
                static (input, _) =>
                    ReferenceResolver.Resolve(input.Left.Left, input.Left.Right, input.Right)
            )
            .WithTrackingName(ResolveStep);

        context.RegisterSourceOutput(results, Produce);

        // One converter per distinct storage of the whole compilation, however many columns use it.
        var storages = results
            .Where(static result => result.Map is { IsTph: false })
            .SelectMany(static (result, _) => result.Map!.EnumStorages.ToImmutableArray())
            .Collect()
            .SelectMany(static (all, _) => all.Distinct().ToImmutableArray())
            .WithTrackingName(EnumStorageStep);

        context.RegisterSourceOutput(storages, static (production, storage) =>
            production.AddSource(storage.HintName, storage.Emit())
        );

        // A refused declaration is reported once, where it is declared, not on every mapping.
        context.RegisterSourceOutput(
            referenceType.Combine(context.CompilationProvider),
            ReportReferenceType
        );

        // Diagnostics need the compilation to find their syntax tree, so only mappings that have
        // some are combined with it; the rest never re-run on an unrelated edit.
        var diagnosed = results.Where(static result => result.Diagnostics.Count > 0);

        context.RegisterSourceOutput(
            diagnosed.Combine(context.CompilationProvider).WithTrackingName(DiagnosticStep),
            ReportDiagnostics
        );

        // The registry needs only the type names of each registration, so a field edit in a
        // mapping does not regenerate it. Slice 1 gates TPH hierarchies until Slices 2/3.
        var registry = results
            .Where(static result => result.Map is { IsTph: false })
            .Select(static (result, _) => result.Map!.RegistryEntry)
            .WithTrackingName(RegistryEntryStep)
            .Collect()
            .Select(static (entries, _) => MappingRegistry.Of(entries))
            .WithTrackingName(RegistryStep);

        // Duplicates are found where every mapping is collected, one value per duplicate mapping;
        // like other diagnostics, only those are paired with the compilation, to locate the class.
        var duplicates = registry.SelectMany(static (registry, _) => registry.Duplicates);

        context.RegisterSourceOutput(
            duplicates.Combine(context.CompilationProvider).WithTrackingName(DuplicateStep),
            ReportDuplicates
        );

        var assemblyName = context.CompilationProvider.Select(
            static (compilation, _) => compilation.AssemblyName
        );

        context.RegisterSourceOutput(registry.Combine(assemblyName), static (production, input) =>
        {
            var (mappings, assembly) = input;

            if (mappings.Entries.Count > 0)
            {
                production.AddSource(
                    MappingRegistryEmitter.HintName,
                    MappingRegistryEmitter.Emit(mappings, assembly)
                );
            }
        });

        return results;
    }

    private static void ReportOrphanedSubclasses(
        SourceProductionContext production,
        (MappingResult Result, Compilation Compilation) input
    )
    {
        var (result, compilation) = input;
        var locator = new SourceLocator(compilation);
        var entityDisplay = result.EntityDisplayName ?? result.EntityIdentity;
        var crossAssemblyRoot = HierarchyResolver.FindCrossAssemblyRoot(
            result.OrphanAncestors,
            compilation
        );

        var diagnostic = crossAssemblyRoot is not null
            ? PipelineDiagnostic.OfSpan(
                MappingDiagnostics.CrossAssemblySubclass,
                result.DeclarationSpan,
                EquatableArray.From([entityDisplay, crossAssemblyRoot])
            )
            : PipelineDiagnostic.OfSpan(
                MappingDiagnostics.SubclassRootNotMapped,
                result.DeclarationSpan,
                EquatableArray.From([entityDisplay])
            );

        production.ReportDiagnostic(diagnostic.ToDiagnostic(locator));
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

    private static void ReportReferenceType(
        SourceProductionContext production,
        (ReferenceTypeModel Model, Compilation Compilation) input
    )
    {
        var (model, compilation) = input;
        var locator = new SourceLocator(compilation);

        if (model.IsDeclared && model.Problem is { } problem)
        {
            production.ReportDiagnostic(
                PipelineDiagnostic
                    .OfSpan(
                        MappingDiagnostics.ReferenceTypeShape,
                        model.Declaration,
                        EquatableArray.From([model.Display, problem])
                    )
                    .ToDiagnostic(locator)
            );
        }

        if (model.Shape is { WarnsAboutNullability: true })
        {
            production.ReportDiagnostic(
                PipelineDiagnostic
                    .OfSpan(
                        MappingDiagnostics.ReferenceTypeNullability,
                        model.Declaration,
                        EquatableArray.From([model.Display])
                    )
                    .ToDiagnostic(locator)
            );
        }
    }

    private static void ReportDuplicates(
        SourceProductionContext production,
        (DuplicateMapping Duplicate, Compilation Compilation) input
    )
    {
        var (duplicate, compilation) = input;
        var mapping = compilation.Assembly.GetTypeByMetadataName(duplicate.MappingMetadataName);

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
        // Slice 1 skips TPH emission cleanly until Slices 2/3/4 add TPH Catalog & Persistence emission.
        if (result.Map is { IsTph: false } map)
        {
            production.AddSource(PersistenceEmitter.HintName(map), PersistenceEmitter.Emit(map));

            production.AddSource(
                map.MappingMetadataName + ".Columns.g.cs",
                ColumnsEmitter.Emit(map)
            );

            if (map.HasAssociations)
            {
                production.AddSource(
                    map.MappingMetadataName + ".Associations.g.cs",
                    AssociationsEmitter.Emit(map)
                );
            }
        }
    }

    /// <summary>
    /// A cheap syntactic filter: a class with a base type named <c>…ClassMapping</c>,
    /// <c>…ClassMapping&lt;T&gt;</c>, <c>…SubclassMapping</c>, or <c>…SubclassMapping&lt;T&gt;</c>,
    /// simple or qualified. The semantic check happens in the reader.
    /// </summary>
    public static bool IsMappingCandidate(SyntaxNode node) =>
        node is ClassDeclarationSyntax { BaseList: { } baseList }
        && baseList.Types.Any(baseType =>
            SimpleNameOf(baseType.Type) is { } name
            && (
                name.EndsWith(ClassMappingName, StringComparison.Ordinal)
                || name.EndsWith(SubclassMappingName, StringComparison.Ordinal)
            )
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
