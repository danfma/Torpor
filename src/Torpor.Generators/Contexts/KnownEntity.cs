using Torpor.Generators.Mapping;

namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a <c>ClassMapping</c> in the compilation. <see cref="Entity"/> is
/// <see langword="null"/> when the mapping was rejected for a diagnostic of its own: the entity is
/// still mapped, so a context that lists it must not report it as missing on top of that.
/// </summary>
internal sealed record KnownEntity(string Identity, ContextEntity? Entity)
{
    public static KnownEntity Of(MappingResult result) =>
        new(result.EntityIdentity, result.Map is { } map ? ContextEntity.Of(map) : null);
}
