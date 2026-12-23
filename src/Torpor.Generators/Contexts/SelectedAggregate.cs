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
    ChildOwner? Owner
)
{
    /// <summary>Whether the entity is mapped as a subtype no row can be of, which is no aggregate.</summary>
    public bool HasNoRows { get; private init; }

    /// <summary>What the entity's owner owns of it; nothing when no collection owns it.</summary>
    public ChildOwnership Ownership => Owner?.Ownership ?? ChildOwnership.None;

    /// <summary>An aggregate whose entity no mapping of the compilation maps.</summary>
    public static SelectedAggregate Unmapped(AggregateDeclaration declaration) =>
        new(declaration, false, null, null);

    /// <summary>An aggregate whose entity no row can be of.</summary>
    public static SelectedAggregate WithoutRows(AggregateDeclaration declaration) =>
        Unmapped(declaration) with
        {
            HasNoRows = true,
        };
}
