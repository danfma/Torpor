namespace Torpor.Sessions.Tracking;

/// <summary>The statement a pending write issues.</summary>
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
