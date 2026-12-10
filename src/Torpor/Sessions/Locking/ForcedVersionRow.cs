using System.Data.Common;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The materializer of the statement of <see cref="LockMode.Force"/> over a version the database
/// generates (ADR-0020, Amendment 4): the version the update returned. An update that matched no row
/// returns no row, which is how a stale entity shows. It reads the one field and stops at the first
/// row. It is total: it judges nothing and throws nothing for a result of another shape, which it
/// reports as unreadable, and the tracker, which owns the outcome, refuses it.
/// </summary>
internal struct ForcedVersionRow : IMaterializer<IncrementOutcome>
{
    private bool _readable;
    private uint? _version;

    /// <summary>Gets what the statement returned.</summary>
    public readonly IncrementOutcome Result =>
        _readable ? IncrementOutcome.ByVersion(_version) : IncrementOutcome.Unreadable();

    /// <summary>Notes whether the result is exactly one column of the version's type, as the dialect must render it (ADR-0016).</summary>
    public void Begin(DbDataReader reader) =>
        _readable = reader.FieldCount == 1 && reader.GetFieldType(0) == typeof(uint);

    /// <summary>
    /// Takes the version of the one returned row, when the result is readable. A generated version is
    /// read as <see cref="uint"/>, the type the driver gives PostgreSQL's <c>xid</c> (the same read as
    /// <c>ReturnedVersion</c>). A row whose version is a database null matched, and the provider broke
    /// its contract by returning no version for it: the result is unreadable, not stale.
    /// </summary>
    /// <param name="reader">The reader, positioned on the row.</param>
    /// <returns><see langword="false"/>: one row is all the statement can return.</returns>
    public bool Take(DbDataReader reader)
    {
        if (!_readable)
        {
            return false;
        }

        if (reader.IsDBNull(0))
        {
            _readable = false;

            return false;
        }

        _version = reader.GetFieldValue<uint>(0);

        return false;
    }
}
