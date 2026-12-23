using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What a context needs of one mapped entity, by value so the pipeline can cache it: its type, its
/// identifier type (as generated code names it and as the CLR identifies it), whether each is
/// public, the generated
/// <c>&lt;Stem&gt;Columns</c> class and its members, the expression of its shape (the instance
/// the generated persistence holds, which a native query's mapped names are looked up by), the
/// collections it owns and the types it maps as components. Built from the mapping generator's own <see cref="EntityMap"/>, because a
/// generator never sees another generator's output (ADR-0023, S3).
/// </summary>
internal sealed record ContextEntity(
    string Identity,
    string Type,
    string Name,
    string IdType,
    string IdIdentity,
    string ColumnsType,
    string Shape,
    bool IsEntityPublic,
    bool IsIdPublic,
    EquatableArray<ContextColumn> Columns,
    EquatableArray<ChildCollection> Collections,
    EquatableArray<string> Components,
    bool IsVersioned
)
{
    /// <summary>Whether a public member can expose the entity and its identifier: both are public.</summary>
    public bool IsPublic => IsEntityPublic && IsIdPublic;

    /// <summary>
    /// The columns a parameter names: the one of exactly its name, or else every one of its name
    /// ignoring case. More than one means the name is ambiguous; none, that it names no column.
    /// </summary>
    public IReadOnlyList<ContextColumn> ColumnsNamed(string parameter)
    {
        var exact = Columns.Where(column => column.Name == parameter).ToList();

        return exact.Count == 1
            ? exact
            :
            [
                .. Columns.Where(column =>
                    string.Equals(column.Name, parameter, StringComparison.OrdinalIgnoreCase)
                ),
            ];
    }

    public static ContextEntity Of(EntityMap map)
    {
        return new ContextEntity(
            map.EntityIdentity,
            map.EntityType,
            map.EntityName,
            map.Identity.FieldType,
            map.IdIdentity,
            map.QualifiedCriteriaType,
            $"{map.QualifiedPersistenceType}.CriteriaShape",
            map.EntityIsPublic,
            map.IdentifierIsPublic,
            EquatableArray.From(
                map.CriteriaColumns.Select(column => new ContextColumn(
                    column.Name,
                    column.ValueType,
                    column.Descriptor is CriteriaDescriptor.Column or CriteriaDescriptor.TextColumn,
                    column.Ordinal,
                    column.Member.IsComponent ? column.Member.Name : null,
                    column.Member.IsComponent ? column.Column.Name : null,
                    column.NonComparabilityReason(map.CriteriaType),
                    column.Column.NullHandling == NullHandling.ReadAsNull,
                    column.Column.EnumMembers,
                    column.Column.Conversion is not null
                ))
            ),
            EquatableArray.From(map.Collections.Select(ChildCollection.Of)),
            EquatableArray.From(map.ComponentTypes),
            map.Version is not null
        );
    }
}
