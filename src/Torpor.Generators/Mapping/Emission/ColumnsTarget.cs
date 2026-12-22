using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The class one columns file describes: the root of a mapping, or a table-per-hierarchy subclass,
/// whose descriptors are typed as the subclass over the shape of its root (ADR-0034, Section 5).
/// <c>Persistence</c> names the class that holds the shape as the file writes it, and
/// <c>IdentifierFactory</c> is the expression that compares a whole composite key.
/// </summary>
internal sealed record ColumnsTarget(
    string? Namespace,
    string MappingMetadataName,
    string TypeStem,
    string EntityType,
    bool IsPublic,
    string Persistence,
    MemberMap Identity,
    IReadOnlyList<CriteriaColumn> Columns,
    string IdentifierFactory
)
{
    public string CriteriaType => GeneratedCodeNames.CriteriaTypeOf(TypeStem);

    public bool HasComponentId => Identity.Kind == MemberKind.ComponentId;

    public static ColumnsTarget Of(EntityMap map) =>
        new(
            map.Namespace,
            map.MappingMetadataName,
            map.TypeStem,
            map.EntityType,
            map.CriteriaIsPublic,
            map.PersistenceType,
            map.Identity,
            map.CriteriaColumns.ToList(),
            $"{TorporRuntime.IdentifierCriteria}.Eq<{map.EntityType}, {map.Identity.FieldType}, {map.QualifiedSnapshotType}, {map.QualifiedPersistenceType}>(id)"
        );

    /// <summary>The root's columns, then those the subclass inherits and declares.</summary>
    public static ColumnsTarget Of(EntityMap root, HierarchySubtype subtype)
    {
        var columns = subtype
            .Members.SelectMany(member =>
                member.Declaration.Columns.Select(
                    (column, offset) =>
                        CriteriaColumn.Of(
                            new PhysicalColumn(
                                member.Declaration,
                                column,
                                member.FirstOrdinal + offset
                            )
                        )
                )
            )
            .ToList();

        return new ColumnsTarget(
            subtype.Mapping.Namespace,
            subtype.Mapping.MappingMetadataName,
            subtype.Mapping.TypeStem,
            subtype.EntityType,
            subtype.Mapping.IsPublic
                && root.IdentifierIsPublic
                && columns.All(column => column.Column.ValueIsPublic),
            root.QualifiedPersistenceType,
            root.Identity,
            columns,
            $"{TorporRuntime.IdentifierCriteria}.RootEq<{subtype.EntityType}, {root.EntityType}, {root.Identity.FieldType}, {root.QualifiedSnapshotType}, {root.QualifiedPersistenceType}>(id)"
        );
    }
}
