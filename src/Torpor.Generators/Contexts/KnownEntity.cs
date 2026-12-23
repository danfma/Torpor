namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a mapping in the compilation. <see cref="Entity"/> is <see langword="null"/>
/// when no code was generated for it, for a diagnostic of its own or of its hierarchy: the entity
/// is still mapped, so a context that lists it must not report it as missing on top of that.
/// A subtype that no row can be of (<see cref="HasNoRows"/>) is the exception: it is mapped for a
/// query that names it, and cannot be an aggregate.
/// </summary>
internal sealed record KnownEntity(string Identity, ContextEntity? Entity, bool HasNoRows = false);
