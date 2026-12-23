using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Contexts.Queries.Signatures;
using Torpor.Generators.Contexts.Queries.Sql;
using Torpor.Generators.Contexts.Queries.Text;
using Torpor.Generators.Contexts.Reading;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// The session context's part of the mapping generator (ADR-0023, Decision 14). It lives in the
/// same generator because it needs the mapped entities, and a generator never sees another one's
/// output. A context is read from the symbol of the class that carries <c>[Aggregate]</c>, paired
/// with the entities it lists, and emitted; its file and its diagnostics are separate outputs, and
/// neither is combined with the compilation.
/// </summary>
internal static class ContextPipeline
{
    /// <summary>Tracking name of the transform that reads the context classes; used by caching tests.</summary>
    public const string ReadStep = "ReadContexts";

    /// <summary>Tracking name of the step that pairs a context with the entities it lists; used by caching tests.</summary>
    public const string SelectStep = "SelectContextEntities";

    /// <summary>Tracking name of the step that binds and emits a context; used by caching tests.</summary>
    public const string EmitStep = "EmitContexts";

    /// <summary>Tracking name of the file of each context, apart from its diagnostics; used by caching tests.</summary>
    public const string FileStep = "ContextFiles";

    /// <summary>Tracking name of the diagnostics of the contexts, one value each; used by caching tests.</summary>
    public const string DiagnosticStep = "ContextDiagnostics";

    public static void Register(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<MappingResult> mappings
    ) =>
        Register(
            context,
            mappings,
            new QueryKinds([
                new AmbiguousLanguageKind(),
                new SignatureQueryKind(),
                new SqlQueryKind(),
                new TextQueryKind(),
            ])
        );

    public static void Register(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<MappingResult> mappings,
        QueryKinds kinds
    )
    {
        var known = mappings
            .Select(static (result, _) => ReadEntity.Of(result))
            .Collect()
            .Select(static (entities, _) => HierarchyEntities.Complete(entities));

        var declarations = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                ContextNames.AggregateAttribute,
                static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                (syntax, cancellation) => ContextReader.Read(syntax, kinds, cancellation)
            )
            .WithTrackingName(ReadStep)
            .Where(static declaration => declaration is not null)
            .Select(static (declaration, _) => declaration!);

        // Every context is paired with every entity, but what leaves this step holds only the
        // entities the context lists: an edit of any other entity gives an equal value, and the
        // steps below stay cached.
        var outputs = declarations
            .Combine(known)
            .Select(static (input, _) => ContextSelection.Of(input.Left, input.Right))
            .WithTrackingName(SelectStep)
            .Select((selection, _) => ContextOutput.Of(selection, kinds))
            .WithTrackingName(EmitStep);

        var files = outputs
            .Where(static output => output.Source is not null)
            .Select(static (output, _) => (output.HintName, Source: output.Source!))
            .WithTrackingName(FileStep);

        context.RegisterSourceOutput(files, static (production, file) =>
            production.AddSource(file.HintName, file.Source)
        );

        var diagnostics = outputs
            .SelectMany(static (output, _) => output.Diagnostics)
            .WithTrackingName(DiagnosticStep);

        context.RegisterSourceOutput(diagnostics, static (production, diagnostic) =>
            production.ReportDiagnostic(diagnostic.ToDiagnostic())
        );
    }
}
