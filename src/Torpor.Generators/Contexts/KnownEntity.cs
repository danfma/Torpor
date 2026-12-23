namespace Torpor.Generators.Contexts;

/// <summary>
/// An entity that has a mapping in the compilation. <see cref="Entity"/> is <see langword="null"/>
/// when no code was generated for it, for a diagnostic of its own or of its hierarchy: the entity
/// is still mapped, so a context that lists it must not report it as missing on top of that.
/// A subtype that no row can be of (<see cref="HasNoRows"/>) is the exception: it is mapped for a
/// query that names it, and cannot be an aggregate.
/// </summary>
/// <param name="Identity">The CLR identity of the entity.</param>
/// <param name="Entity">What a context generates from.</param>
/// <param name="Owner">What it declares to own, which a class no row can be of does not.</param>
internal sealed record KnownEntity(
    string Identity,
    ContextEntity? Entity,
    CollectionOwner? Owner = null
)
{
    /// <summary>Whether it is an abstract subtype with no concrete type below it.</summary>
    public bool HasNoRows { get; private init; }

    public static KnownEntity WithoutRows(string identity) =>
        new(identity, null) { HasNoRows = true };
}
