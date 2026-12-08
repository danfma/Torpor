namespace Torpor.Generators.Contexts;

/// <summary>
/// A collection that owns an aggregate's entity as its child: the owner, the collection, and
/// whether the collection owns the child's key column too (ADR-0019), in which case the session
/// refuses a child that is in no collection.
/// </summary>
internal sealed record OwningCollection(string Owner, string Collection, bool OwnsKey);
