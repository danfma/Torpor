using Torpor.Generators.Mapping;
using Torpor.Layout;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A one-to-many collection of an entity, as a context sees it: its name, the child's CLR identity,
/// whether the collection owns its children, which makes a child an unusual aggregate root, and
/// whether it owns the child's key column (<c>.Key(...)</c>, ADR-0019).
/// </summary>
internal sealed record OwnedCollection(
    string Name,
    string ChildIdentity,
    bool OwnsChildren,
    bool OwnsKey
)
{
    // Cascade.All | Cascade.DeleteOrphans, in the values the runtime declares its flags with.
    private const int OwningCascade =
        CascadeFlags.Persist | CascadeFlags.Remove | CascadeFlags.DeleteOrphans;

    /// <summary>Whether a cascade saves, deletes and orphan-deletes the children with their owner.</summary>
    public static bool OwnsItsChildren(int cascade) => (cascade & OwningCascade) == OwningCascade;

    public static OwnedCollection Of(CollectionMap collection) =>
        new(
            collection.Name,
            collection.ChildIdentity,
            OwnsItsChildren(collection.Cascade),
            collection.IsKeyOwning
        );
}
