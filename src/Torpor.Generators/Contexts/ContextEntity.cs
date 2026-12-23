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
/// the generated persistence holds, which a native query's mapped names are looked up by) and the
/// types it maps as components. What its collections own is in <see cref="CollectionOwner"/>. Built from the mapping generator's own <see cref="EntityMap"/>, because a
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
    EquatableArray<string> Components,
    bool IsVersioned,
    EquatableArray<string> BaseIdentities = default,
    EquatableArray<string> CollectionNames = default
)
{
    /// <summary>Whether a public member can expose the entity and its identifier: both are public.</summary>
    public bool IsPublic => IsEntityPublic && IsIdPublic;

    /// <summary>Whether the entity is a subtype of the class of <paramref name="identity"/> in its hierarchy.</summary>
    public bool DerivesFrom(string identity) => BaseIdentities.Contains(identity);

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
            ColumnsOf(map.CriteriaColumns, map.CriteriaType),
            EquatableArray.From(map.ComponentTypes),
            map.Version is not null,
            CollectionNames: CollectionNamesOf(map)
        );
    }

    /// <summary>
    /// The names of every collection of the entity's own class, of any kind. A query cannot read one
    /// yet, and says so instead of saying the member is not mapped.
    /// </summary>
    private static EquatableArray<string> CollectionNamesOf(EntityMap map) =>
        EquatableArray.From(
            map.Collections.Select(collection => collection.Name)
                .Concat(map.ElementCollections.Select(bag => bag.Name))
                .Concat(map.ManyToMany.Select(collection => collection.Name))
                .Concat(
                    map.Hierarchy is { } hierarchy
                        ? hierarchy
                            .ElementCollections.Where(element =>
                                element.DeclaringIdentity == map.EntityIdentity
                            )
                            .Select(element => element.Declaration.Name)
                        : []
                )
        );

    /// <summary>
    /// A subtype of a hierarchy: the shape, the identifier and the version of its root, the columns
    /// of the root, of its ancestors and of itself under its own columns class. It lists no
    /// components: the root lists those of every subtype and is searched with it, and a copy here
    /// would change what a context selects on an edit of a sibling.
    /// </summary>
    public static ContextEntity Of(EntityMap root, HierarchySubtype subtype, SubclassMap subclass)
    {
        return Of(root) with
        {
            Identity = subtype.EntityIdentity,
            Type = subtype.EntityType,
            Name = subclass.EntityName,
            ColumnsType = subclass.QualifiedCriteriaType,
            IsEntityPublic = subclass.EntityIsPublic,
            Columns = ColumnsOf(subtype.CriteriaColumns, subclass.CriteriaType),
            Components = default,
            BaseIdentities = EquatableArray.From(
                subtype.ChainIdentities.Where(identity => identity != subtype.EntityIdentity)
            ),
        };
    }

    private static EquatableArray<ContextColumn> ColumnsOf(
        IEnumerable<CriteriaColumn> columns,
        string columnsType
    ) =>
        EquatableArray.From(
            columns.Select(column => new ContextColumn(
                column.Name,
                column.ValueType,
                column.Descriptor is CriteriaDescriptor.Column or CriteriaDescriptor.TextColumn,
                column.Ordinal,
                column.Member.IsComponent ? column.Member.Name : null,
                column.Member.IsComponent ? column.Column.Name : null,
                column.NonComparabilityReason(columnsType),
                column.Column.NullHandling == NullHandling.ReadAsNull,
                column.Column.EnumMembers,
                StorageOf(column.Column.Conversion)
            ))
        );

    private static ColumnStorage StorageOf(ColumnConversion? conversion) =>
        conversion switch
        {
            null => ColumnStorage.AsIs,
            EnumConversion => ColumnStorage.EnumMapping,
            _ => ColumnStorage.Converter,
        };
}
