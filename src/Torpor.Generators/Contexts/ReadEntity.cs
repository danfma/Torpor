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
    SubclassMap? Subclass = null,
    EntityMap? Root = null
)
{
    public static ReadEntity Of(MappingResult result) =>
        result switch
        {
            { Subclass: { } subclass } => new(result.EntityIdentity, null, subclass),
            { Map: { HasPersistence: true } map } => new(
                result.EntityIdentity,
                ContextEntity.Of(map),
                Root: map.Hierarchy is null ? null : map
            ),
            _ => new(result.EntityIdentity, null),
        };
}
