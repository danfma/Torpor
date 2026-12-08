namespace Torpor.Generators.Contexts;

/// <summary>
/// An aggregate of a context with what the mappings say of its entity. <see cref="Entity"/> is
/// <see langword="null"/> when the entity has no mapping (<see cref="IsMapped"/> is false) or its
/// mapping was rejected. <see cref="Owner"/> and <see cref="Collection"/> name the first
/// collection that owns the entity as its child, if any.
/// </summary>
internal sealed record SelectedAggregate(
    AggregateDeclaration Declaration,
    bool IsMapped,
    ContextEntity? Entity,
    string? Owner,
    string? Collection
);
