namespace Torpor.Sessions.Tracking;

/// <summary>
/// The statement a pending write issues. The numeric order of the values is the order a flush
/// writes them in (ADR-0007, Decision 4): <c>PendingWriteCursor</c> walks them by value.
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
}
