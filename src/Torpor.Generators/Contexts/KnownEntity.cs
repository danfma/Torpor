using System.Linq;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a mapping in the compilation. <see cref="Entity"/> is <see langword="null"/>
/// when the mapping was rejected for a diagnostic of its own, and when the entity is a type of a
/// hierarchy, which <see cref="Hierarchy"/> then names: the entity is still mapped, so a context
/// that lists it must not report it as missing on top of that.
/// </summary>
/// <param name="Identity">The CLR identity of the entity.</param>
/// <param name="Entity">What a context generates from.</param>
/// <param name="Hierarchy">The type of a hierarchy it is.</param>
/// <param name="HierarchyCollections">
/// The collections a type of a hierarchy declares: what they own of their children holds for a
/// context, though it takes no hierarchy as an aggregate.
/// </param>
internal sealed record KnownEntity(
    string Identity,
    ContextEntity? Entity,
    MappedEntityName? Hierarchy = null,
    EquatableArray<ChildCollection> HierarchyCollections = default
)
{
    /// <summary>The name a diagnostic gives the entity, when it is known.</summary>
    public string? Name => Entity?.Name ?? Hierarchy?.Name;

    /// <summary>The collections the entity declares.</summary>
    public EquatableArray<ChildCollection> Collections =>
        Entity?.Collections ?? HierarchyCollections;

    public static KnownEntity Of(MappingResult result) =>
        result switch
        {
            { Subclass: { } subclass } => InHierarchy(
                result,
                subclass.EntityName,
                subclass.Collections
            ),
            { Map: { IsTph: true } root } => InHierarchy(result, root.EntityName, root.Collections),
            _ => new(result.EntityIdentity, result.Map is { } map ? ContextEntity.Of(map) : null),
        };

    private static KnownEntity InHierarchy(
        MappingResult result,
        string name,
        EquatableArray<CollectionMap> collections
    ) =>
        new(
            result.EntityIdentity,
            null,
            new MappedEntityName(name, result.EntityIdentity),
            EquatableArray.From(collections.Select(ChildCollection.Of))
        );
}
