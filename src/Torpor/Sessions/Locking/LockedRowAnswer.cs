using System.Data.Common;
using Torpor.Sessions.Queries;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The materializer of the statement that locks and verifies the row of a tracked entity
/// (ADR-0020, Decision 3): whether a row answered. It reads no column and stops at the first row.
/// </summary>
internal struct LockedRowAnswer : IMaterializer<bool>
{
    private bool _answered;

    /// <summary>Gets whether the row exists, with the version the statement asked for, and is visible.</summary>
    public readonly bool Result => _answered;

    /// <summary>Does nothing: no column is read.</summary>
    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _answered = true;

        return false;
    }
}
