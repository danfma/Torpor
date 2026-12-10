namespace Torpor.Generators.Contexts;

/// <summary>
/// The collection that owns an aggregate's entity as its child: the entity that has the
/// collection, the collection, and what it owns of the child.
/// </summary>
internal sealed record ChildOwner(string OwnerEntity, string Collection, ChildOwnership Ownership);
