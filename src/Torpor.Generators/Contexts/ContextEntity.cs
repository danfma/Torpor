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
/// <c>&lt;Stem&gt;Columns</c> class and its members, and the
/// collections it owns. Built from the mapping generator's own <see cref="EntityMap"/>, because a
/// generator never sees another generator's output (ADR-0023, S3).
/// </summary>
internal sealed record ContextEntity(
    string Identity,
    string Type,
    string Name,
    string IdType,
    string IdIdentity,
    string ColumnsType,
    bool IsEntityPublic,
    bool IsIdPublic,
    EquatableArray<ContextColumn> Columns,
    EquatableArray<ChildCollection> Collections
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
        var columns = map.PhysicalColumns.Select(physical => new ContextColumn(
            physical.Member.CriteriaNameOf(physical.Column),
            physical.Column.CriteriaValueType,
            !physical.Member.IsGeneratedVersion
        ));

        return new ContextEntity(
            map.EntityIdentity,
            map.EntityType,
            map.EntityName,
            map.Identity.FieldType,
            map.IdIdentity,
            map.QualifiedCriteriaType,
            map.EntityIsPublic,
            map.Identity.Columns[0].ValueIsPublic,
            EquatableArray.From(columns),
            EquatableArray.From(map.Collections.Select(ChildCollection.Of))
        );
    }
}
