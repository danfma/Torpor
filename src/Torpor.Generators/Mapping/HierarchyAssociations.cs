using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The one numbering of the associations of a hierarchy (ADR-0034, §4.2). The runtime keeps one
/// array of each kind for the whole hierarchy, where the position of an edge is the index of its
/// loader and of its descriptors, so the root's keep their positions and those of each subtype
/// follow in canonical order. A collection of a subtype is named after it, so siblings may declare
/// the same field.
/// </summary>
internal sealed class HierarchyAssociations
{
    private readonly string _prefix;
    private readonly List<HierarchyCollection> _collections;
    private readonly List<HierarchyElementCollection> _elementCollections;

    private int _references;

    public HierarchyAssociations(EntityMap root, string prefix)
    {
        _prefix = prefix;
        _references = root.References.Count();

        _collections = root
            .Collections.Select(collection => new HierarchyCollection(
                collection,
                collection.Name,
                root.EntityType,
                root.EntityIdentity
            ))
            .ToList();

        _elementCollections = root
            .ElementCollections.Select(bag => new HierarchyElementCollection(
                bag,
                bag.Name,
                root.EntityType,
                root.EntityIdentity
            ))
            .ToList();
    }

    public IReadOnlyList<HierarchyCollection> Collections => _collections;

    public IReadOnlyList<HierarchyElementCollection> ElementCollections => _elementCollections;

    /// <summary>
    /// Numbers the associations <paramref name="subclass"/> declares, the subtype at
    /// <paramref name="index"/> in canonical order, and gives its members with their references
    /// renumbered. Call it for each subtype a row can be of, in canonical order.
    /// </summary>
    public IReadOnlyList<MemberMap> Number(SubclassMap subclass, int index)
    {
        foreach (var collection in subclass.Collections)
        {
            _collections.Add(
                new HierarchyCollection(
                    collection with
                    {
                        Index = _collections.Count,
                    },
                    NameIn(index, collection.Name),
                    subclass.EntityType,
                    subclass.EntityIdentity
                )
            );
        }

        foreach (var bag in subclass.ElementCollections)
        {
            _elementCollections.Add(
                new HierarchyElementCollection(
                    bag with
                    {
                        Index = _elementCollections.Count,
                    },
                    NameIn(index, bag.Name),
                    subclass.EntityType,
                    subclass.EntityIdentity
                )
            );
        }

        var numbers = new Dictionary<MemberMap, int>();

        foreach (var member in subclass.References)
        {
            numbers.Add(member, _references++);
        }

        return subclass
            .Members.Select(member =>
                member.IsReference
                    ? member with
                    {
                        Reference = member.Reference! with { Index = numbers[member] },
                    }
                    : member
            )
            .ToList();
    }

    /// <summary>The name generated persistence code gives what the subtype at <paramref name="index"/> declares.</summary>
    public string NameIn(int index, string name) => $"{_prefix}s{index}_{name}";
}

/// <summary>A collection of a hierarchy under the number the hierarchy gives it.</summary>
/// <param name="Declaration">The collection as its mapping declares it, renumbered.</param>
/// <param name="GeneratedName">The name of its accessors, which no sibling shares.</param>
/// <param name="DeclaringType">The class that has the field, as generated code names it.</param>
/// <param name="DeclaringIdentity">The identity of that class.</param>
internal sealed record HierarchyCollection(
    CollectionMap Declaration,
    string GeneratedName,
    string DeclaringType,
    string DeclaringIdentity
)
{
    /// <summary>The collection as generated persistence code names it.</summary>
    public CollectionMap Collection => Declaration with { Name = GeneratedName };
}

/// <summary>An element collection of a hierarchy under the number the hierarchy gives it.</summary>
/// <param name="Declaration">The bag as its mapping declares it, renumbered.</param>
/// <param name="GeneratedName">The name of its accessors, which no sibling shares.</param>
/// <param name="DeclaringType">The class that has the field, as generated code names it.</param>
/// <param name="DeclaringIdentity">The identity of that class.</param>
internal sealed record HierarchyElementCollection(
    ElementBagMap Declaration,
    string GeneratedName,
    string DeclaringType,
    string DeclaringIdentity
)
{
    /// <summary>The bag as generated persistence code names it.</summary>
    public ElementBagMap Bag => Declaration with { Name = GeneratedName };
}
