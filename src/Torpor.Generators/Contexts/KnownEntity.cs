using Torpor.Generators.Mapping;

namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a mapping in the compilation. <see cref="Entity"/> is <see langword="null"/>
/// when the mapping was rejected for a diagnostic of its own: the entity is still mapped, so a
/// context that lists it must not report it as missing on top of that. A type of a hierarchy
/// other than its root is read in two halves, its own mapping (<see cref="Subclass"/>) and the
/// layout its root holds (<see cref="Root"/>), which <see cref="HierarchyEntities"/> joins.
/// </summary>
internal sealed record KnownEntity(
    string Identity,
    ContextEntity? Entity,
    SubclassMap? Subclass = null,
    EntityMap? Root = null
)
{
    public static KnownEntity Of(MappingResult result) =>
        result switch
        {
            { Subclass: { } subclass } => new(result.EntityIdentity, null, subclass),
            { Map: { } map } => new(
                result.EntityIdentity,
                ContextEntity.Of(map),
                Root: map.Hierarchy is null ? null : map
            ),
            _ => new(result.EntityIdentity, null),
        };
}
