using Torpor.Generators.Mapping;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A one-to-many collection of an entity, as a context sees it: its name, the child's CLR identity
/// and what it owns of its children, as the mapping model says it.
/// </summary>
internal sealed record ChildCollection(string Name, string ChildIdentity, ChildOwnership Ownership)
{
    public static ChildCollection Of(CollectionMap collection) =>
        new(collection.Name, collection.ChildIdentity, OwnershipOf(collection));

    private static ChildOwnership OwnershipOf(CollectionMap collection) =>
        collection.IsKeyOwning ? ChildOwnership.RowsAndKey
        : collection.OwnsItsChildren ? ChildOwnership.Rows
        : ChildOwnership.None;
}
