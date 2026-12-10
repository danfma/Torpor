namespace Torpor.Sessions.Tracking;

/// <summary>
/// The statement a pending write issues. The order a flush writes them in is not the numeric order
/// of the values: <see cref="FlushOrder"/> owns it (ADR-0007, Decision 4).
/// </summary>
internal enum WriteKind : byte
{
    /// <summary>No write: the <c>default</c> of <see cref="PendingWrite"/>.</summary>
    None = 0,

    /// <summary>An <c>INSERT</c> of every column.</summary>
    Insert = 1,

    /// <summary>An <c>UPDATE</c> of the changed columns only.</summary>
    Update = 2,

    /// <summary>A <c>DELETE</c> by key.</summary>
    Delete = 3,

    /// <summary>
    /// An <c>UPDATE</c> that writes only the version of a loaded owner whose collection changed
    /// (ADR-0024): the owner guard, sent before every other write.
    /// </summary>
    VersionOnly = 4,
}
