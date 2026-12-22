using System.Linq;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// Refuses with TORP0166 what a context asks of a type of a table-per-hierarchy mapping, which
/// repositories and queries do not support until ADR-0034 Slice 7.
/// </summary>
internal static class HierarchyRules
{
    private const string Reason =
        "session contexts do not support table-per-hierarchy inheritance yet";

    /// <summary>The refusal of an aggregate whose entity is in a hierarchy, or <see langword="null"/>.</summary>
    public static (PipelineDiagnostic Diagnostic, string Reason)? RefusalOf(
        ContextSelection selection,
        AggregateDeclaration aggregate
    ) =>
        selection.HierarchyTypes.Any(type => type.Identity == aggregate.EntityIdentity)
            ? (
                PipelineDiagnostic.Of(
                    MappingDiagnostics.HierarchyFeatureNotSupported,
                    aggregate.Attribute,
                    $"The aggregate of '{aggregate.EntityDisplay}', a type of a hierarchy, in context '{selection.Declaration.Name}'"
                ),
                Reason
            )
            : null;

    /// <summary>
    /// The refused query of a method that returns, takes or names a type of a hierarchy, or
    /// <see langword="null"/>.
    /// </summary>
    public static BoundQuery? RefusalOf(ContextSelection selection, QueryMethod method)
    {
        var used = selection.HierarchyTypes.FirstOrDefault(type =>
            type.Identity == method.Return.RowIdentity
            || method.Parameters.Any(parameter => parameter.TypeIdentity == type.Identity)
            || method.Source.EntityNames.Any(name => Names(selection, name, type))
        );

        return used is null
            ? null
            : BoundQuery.Refused(
                method,
                [
                    PipelineDiagnostic.Of(
                        MappingDiagnostics.HierarchyFeatureNotSupported,
                        method.Identifier,
                        $"The query '{method.Name}', which uses '{used.Name}', a type of a hierarchy,"
                    ),
                ]
            );
    }

    /// <summary>A simple name that a flat entity also has stands for that one, as it did before.</summary>
    private static bool Names(ContextSelection selection, string name, MappedEntityName type) =>
        name == type.Identity
        || (name == type.Name && selection.Referenced.All(entity => entity.Name != name));
}
