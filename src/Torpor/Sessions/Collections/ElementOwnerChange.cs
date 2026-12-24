namespace Torpor.Sessions.Collections;

/// <summary>
/// What last happened to the rows of one owner's element collection, numbered by the loader's
/// counter (ADR-0036, Decision 2). A list that saw a lower number is out of date.
/// </summary>
internal sealed class ElementOwnerChange
{
    /// <summary>Gets or sets the number of the last accepted write since the owner was recorded.</summary>
    public int ReplacedAt { get; set; }

    /// <summary>Gets or sets the number of the last deletion or eviction of the owner.</summary>
    public int RemovedAt { get; set; }
}
