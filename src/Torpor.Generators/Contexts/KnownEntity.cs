using Torpor.Generators.Mapping;

namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a mapping in the compilation. <see cref="Entity"/> is <see langword="null"/>
/// when the mapping was rejected for a diagnostic of its own, and when the entity is a type of a
/// hierarchy, which <see cref="Hierarchy"/> then names: the entity is still mapped, so a context
/// that lists it must not report it as missing on top of that.
/// </summary>
internal sealed record KnownEntity(
    string Identity,
    ContextEntity? Entity,
    MappedEntityName? Hierarchy = null
)
{
    public static KnownEntity Of(MappingResult result) =>
        result switch
        {
            { Subclass: { } subclass } => InHierarchy(result, subclass.EntityName),
            { Map: { IsTph: true } root } => InHierarchy(result, root.EntityName),
            _ => new(result.EntityIdentity, result.Map is { } map ? ContextEntity.Of(map) : null),
        };

    private static KnownEntity InHierarchy(MappingResult result, string name) =>
        new(result.EntityIdentity, null, new MappedEntityName(name, result.EntityIdentity));
}
