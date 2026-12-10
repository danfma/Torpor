using System.Data.Common;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The materializer of the statement of <see cref="LockMode.Force"/> over a version the database
/// generates (ADR-0020, Amendment 4): the version the update returned. An update that matched no row
/// returns none, which is how a stale entity shows. It reads the one field and stops at the first
/// row. It judges nothing: a statement without the version column is reported as such, and the
/// tracker, which owns the outcome, refuses it.
/// </summary>
internal struct ForcedVersionRow : IMaterializer<IncrementOutcome>
{
    private bool _hasVersionColumn;
    private uint? _version;

    /// <summary>Gets what the statement returned.</summary>
    public readonly IncrementOutcome Result =>
        _hasVersionColumn
            ? IncrementOutcome.ByVersion(_version)
            : IncrementOutcome.WithoutVersionColumn();

    /// <summary>Notes whether the statement returns one field, as the dialect must render it (ADR-0016).</summary>
    public void Begin(DbDataReader reader) => _hasVersionColumn = reader.FieldCount == 1;

    /// <summary>
    /// Takes the version of the one returned row. A generated version is read as <see cref="uint"/>,
    /// the type the driver gives PostgreSQL's <c>xid</c> (the same read as <c>ReturnedVersion</c>).
    /// </summary>
    /// <param name="reader">The reader, positioned on the row.</param>
    /// <returns><see langword="false"/>: one row is all the statement can return.</returns>
    public bool Take(DbDataReader reader)
    {
        if (_hasVersionColumn)
        {
            _version = reader.GetFieldValue<uint>(0);
        }

        return false;
    }
}
