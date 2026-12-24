namespace Torpor.Sessions.Collections;

/// <summary>
/// Whether the child table is known to hold rows for a bag's owner (ADR-0036, Decision 2).
/// </summary>
internal enum StoredRowsState : byte
{
    /// <summary>Unloaded, adopted from another list, or superseded by another write: <c>DELETE</c> must run.</summary>
    Unknown = 0,

    /// <summary>Confirmed zero rows by load or accepted empty flush: <c>DELETE</c> may be skipped.</summary>
    Empty = 1,

    /// <summary>Confirmed at least one row in the database: <c>DELETE</c> must run.</summary>
    NonEmpty = 2,
}
