namespace Torpor.Layout;

/// <summary>
/// The values of the flags of <c>Torpor.Mapping.Cascade</c> (ADR-0009, Decision 5): what the runtime
/// declares its enum with and what <c>Torpor.Generators</c> reads a mapping's cascade against. One
/// source, linked into both projects as a file (the generator cannot reference the runtime), so the
/// two sides cannot drift.
/// </summary>
internal static class CascadeFlags
{
    /// <summary>An untracked member of a modified collection is added.</summary>
    public const int Persist = 1;

    /// <summary>Deleting the owner deletes its members.</summary>
    public const int Remove = 2;

    /// <summary>A member removed from the collection is deleted.</summary>
    public const int DeleteOrphans = 4;

    /// <summary>
    /// The cascade of a collection that owns its children (<c>Cascade.All | Cascade.DeleteOrphans</c>):
    /// they are saved with their owner, deleted with it, and deleted when removed from it.
    /// </summary>
    public const int Owning = Persist | Remove | DeleteOrphans;

    /// <summary>Every flag there is: a cascade with a bit outside these is not one. Today no flag exists outside the owning cascade.</summary>
    public const int Defined = Owning;
}
