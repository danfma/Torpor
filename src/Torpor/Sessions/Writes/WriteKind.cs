namespace Torpor.Sessions.Writes;

/// <summary>
/// The statement a pending write issues. The order a flush writes them in is not the numeric order
/// of the values: <c>FlushOrder</c> owns it (ADR-0007, Decision 4).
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

    /// <summary>
    /// A set-based <c>DELETE</c> clearing an element collection's rows for an owner (ADR-0036);
    /// unchecked because it may affect zero rows.
    /// </summary>
    ElementDelete = 5,

    /// <summary>
    /// A single-row <c>INSERT</c> of one element into an element collection's child table
    /// (ADR-0036); checked to affect exactly one row.
    /// </summary>
    ElementInsert = 6,

    /// <summary>
    /// A set-based <c>DELETE</c> of every join row of an owner (ADR-0035): the owner is deleted, or
    /// its list was replaced. Unchecked because it may affect zero rows.
    /// </summary>
    JoinDeleteByOwner = 7,

    /// <summary>A <c>DELETE</c> of one join row (ADR-0035); checked to affect exactly one row.</summary>
    JoinDelete = 8,

    /// <summary>An <c>INSERT</c> of one join row (ADR-0035).</summary>
    JoinInsert = 9,
}
