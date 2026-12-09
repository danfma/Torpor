namespace Torpor.Generators.Contexts;

/// <summary>
/// An aggregate of a context with what the mappings say of its entity. <see cref="Entity"/> is
/// <see langword="null"/> when the entity has no mapping (<see cref="IsMapped"/> is false) or its
/// mapping was rejected. <see cref="Owner"/> is the collection that owns the entity as its child,
/// if any: the one that owns the most of it, its key before its rows, then the first by owner and
/// name.
/// </summary>
internal sealed record SelectedAggregate(
    AggregateDeclaration Declaration,
    bool IsMapped,
    ContextEntity? Entity,
    ChildOwner? Owner,
    RepositoryPart? Part = null
)
{
    /// <summary>What the entity's owner owns of it; nothing when no collection owns it.</summary>
    public ChildOwnership Ownership => Owner?.Ownership ?? ChildOwnership.None;

    /// <summary>An aggregate whose entity no mapping of the compilation maps.</summary>
    public static SelectedAggregate Unmapped(
        AggregateDeclaration declaration,
        RepositoryPart? part
    ) => new(declaration, false, null, null, part);
}
