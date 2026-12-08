using Torpor.Layout;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A one-to-many collection of an entity, as a context sees it: its name, the child's CLR identity
/// and whether the collection owns its children, which makes a child an unusual aggregate root.
/// </summary>
internal sealed record OwnedCollection(string Name, string ChildIdentity, bool OwnsChildren)
{
    // Cascade.All | Cascade.DeleteOrphans, in the values the runtime declares its flags with.
    private const int OwningCascade =
        CascadeFlags.Persist | CascadeFlags.Remove | CascadeFlags.DeleteOrphans;

    /// <summary>Whether a cascade saves, deletes and orphan-deletes the children with their owner.</summary>
    public static bool OwnsItsChildren(int cascade) => (cascade & OwningCascade) == OwningCascade;
}
