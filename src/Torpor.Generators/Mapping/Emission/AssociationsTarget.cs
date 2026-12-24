using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The class one associations file describes: the root of a mapping, or a table-per-hierarchy
/// subclass, whose descriptors are typed as the subclass over the shape and the edges of its root
/// (ADR-0034, Section 5). <c>Persistence</c> names the class that holds the shape as the file writes it.
/// </summary>
internal sealed record AssociationsTarget(
    string? Namespace,
    string MappingMetadataName,
    string TypeName,
    string EntityType,
    bool IsPublic,
    string Persistence,
    IReadOnlyList<MemberMap> References,
    IReadOnlyList<CollectionMap> Collections,
    IReadOnlyList<ElementBagMap> ElementCollections,
    IReadOnlyList<ManyToManyMap> ManyToMany
)
{
    public bool IsEmpty =>
        References.Count == 0
        && Collections.Count == 0
        && ElementCollections.Count == 0
        && ManyToMany.Count == 0;

    public static AssociationsTarget Of(EntityMap map) =>
        new(
            map.Namespace,
            map.MappingMetadataName,
            map.AssociationsType,
            map.EntityType,
            map.AssociationsArePublic,
            map.PersistenceType,
            map.LoadableReferences.ToList(),
            map.Collections.ToList(),
            map.ElementCollections.ToList(),
            map.ManyToMany.ToList()
        );

    /// <summary>The root's associations, then those the subclass inherits and declares.</summary>
    public static AssociationsTarget Of(EntityMap root, HierarchySubtype subtype)
    {
        var model = root.Hierarchy!;

        var chain = new HashSet<string>(subtype.ChainIdentities);

        var references = subtype
            .Members.Select(member => member.Declaration)
            .Where(member => member.IsReference && !member.Reference!.IsKeyOnly)
            .OrderBy(member => member.Reference!.Index)
            .ToList();

        var collections = model
            .Collections.Where(collection => chain.Contains(collection.DeclaringIdentity))
            .Select(collection => collection.Declaration)
            .ToList();

        var elementCollections = model
            .ElementCollections.Where(element => chain.Contains(element.DeclaringIdentity))
            .Select(element => element.Declaration)
            .ToList();

        // Only the root declares a many-to-many (ADR-0035), and every subclass inherits it.
        var manyToMany = root.ManyToMany.ToList();

        return new AssociationsTarget(
            subtype.Mapping.Namespace,
            subtype.Mapping.MappingMetadataName,
            GeneratedCodeNames.AssociationsTypeOf(subtype.Mapping.TypeStem),
            subtype.EntityType,
            subtype.Mapping.IsPublic
                && references.All(member => member.Reference!.TargetIsPublic)
                && collections.All(collection => collection.ChildIsPublic)
                && elementCollections.All(element => element.ElementIsPublic)
                && manyToMany.All(collection => collection.TargetIsPublic),
            root.QualifiedPersistenceType,
            references,
            collections,
            elementCollections,
            manyToMany
        );
    }
}
