using Torpor.Generators.Mapping;

namespace Torpor.Generators.Contexts;

/// <summary>
/// One mapping as it is read, before <see cref="HierarchyEntities"/> joins the two halves of a
/// subtype of a hierarchy: its own mapping (<see cref="Subclass"/>) and the layout its root holds
/// (<see cref="Root"/>).
/// </summary>
internal sealed record ReadEntity(
    string Identity,
    ContextEntity? Entity,
    CollectionOwner? Owner = null,
    SubclassMap? Subclass = null,
    EntityMap? Root = null
)
{
    public static ReadEntity Of(MappingResult result) =>
        result switch
        {
            { Subclass: { } subclass } => new(
                result.EntityIdentity,
                null,
                CollectionOwner.Of(subclass.EntityName, subclass.Collections),
                Subclass: subclass
            ),
            { Map: { } map } => new(
                result.EntityIdentity,
                map.HasPersistence ? ContextEntity.Of(map) : null,
                CollectionOwner.Of(map.EntityName, map.Collections),
                Root: map is { HasPersistence: true, Hierarchy: not null } ? map : null
            ),
            _ => new(result.EntityIdentity, null),
        };
}
