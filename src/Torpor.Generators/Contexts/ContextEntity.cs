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
    EquatableArray<string> CollectionNames,
    EquatableArray<string> ManyToManyNames,
    EquatableArray<string> BaseIdentities = default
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
            EquatableArray.From(CollectionNamesOf(map.Collections, map.ElementCollections)),
            EquatableArray.From(map.ManyToMany.Select(collection => collection.Name))
        );
    }

    /// <summary>
    /// A subtype of a hierarchy: the shape, the identifier and the version of its root, the columns
    /// of the root, of its ancestors and of itself under its own columns class, and the collections
    /// of the root and of <paramref name="chain"/>: its ancestors below the root and itself. It lists no
    /// components: the root lists those of every subtype and is searched with it, and a copy here
    /// would change what a context selects on an edit of a sibling.
    /// </summary>
    public static ContextEntity Of(
        EntityMap root,
        HierarchySubtype subtype,
        SubclassMap subclass,
        IEnumerable<SubclassMap> chain
    )
    {
        var entity = Of(root);

        var collections = chain.SelectMany(node =>
            CollectionNamesOf(node.Collections, node.ElementCollections)
        );

        return entity with
        {
            CollectionNames = EquatableArray.From(entity.CollectionNames.Concat(collections)),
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

    private static IEnumerable<string> CollectionNamesOf(
        EquatableArray<CollectionMap> collections,
        EquatableArray<ElementBagMap> elements
    ) => collections.Select(collection => collection.Name).Concat(elements.Select(bag => bag.Name));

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
                column.Column.EnumMembers
            ))
        );
}
