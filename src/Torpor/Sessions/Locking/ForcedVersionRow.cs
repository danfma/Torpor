using System;
using System.Data.Common;
using Torpor.Sessions.Queries;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The materializer of the statement of <see cref="LockMode.Force"/> over a version the database
/// generates (ADR-0020, Amendment 4): the version the update returned. An update that matched no row
/// returns none, which is how a stale entity shows. It reads the one field and stops at the first row.
/// </summary>
internal struct ForcedVersionRow : IMaterializer<uint?>
{
    private uint? _version;

    /// <summary>Gets the version the row held, or <see langword="null"/> when no row answered.</summary>
    public readonly uint? Result => _version;

    /// <summary>Checks the statement returns one field, as the dialect must render it (ADR-0016).</summary>
    /// <exception cref="InvalidOperationException">The statement returns no version: the dialect did not render the <c>RETURNING</c> list.</exception>
    public readonly void Begin(DbDataReader reader)
    {
        if (reader.FieldCount != 1)
        {
            throw new InvalidOperationException(
                "LockMode.Force returned no generated version, so the entity cannot learn the new one. The dialect must render the RETURNING list of the statement (ADR-0016)."
            );
        }
    }

    /// <summary>
    /// Takes the version of the one returned row. A generated version is read as <see cref="uint"/>,
    /// the type the driver gives PostgreSQL's <c>xid</c> (the same read as <c>ReturnedVersion</c>).
    /// </summary>
    /// <param name="reader">The reader, positioned on the row.</param>
    /// <returns><see langword="false"/>: one row is all the statement can return.</returns>
    public bool Take(DbDataReader reader)
    {
        _version = reader.GetFieldValue<uint>(0);

        return false;
    }
}
