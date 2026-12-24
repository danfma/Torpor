using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// What a write that returns rows reported: the rows it affected, and, for a write that returns its
/// version (ADR-0016, Decision 4), whether a row with exactly one field came back and the version in
/// it. A source that reads its own rows (<see cref="IReturnedRowsReader"/>) gives no version.
/// </summary>
/// <param name="Affected">The rows the statement affected.</param>
/// <param name="Returned">Whether a row came back with exactly one field.</param>
/// <param name="Version">The version in that row; 0 when none came back.</param>
internal readonly record struct ReturnedVersion(int Affected, bool Returned, uint Version)
{
    /// <summary>
    /// Runs a write that returns its version (<c>RETURNING</c>) and reads what it returned. The rows
    /// the statement affected are read after the reader is disposed, where the driver has them.
    /// </summary>
    /// <param name="command">The prepared command.</param>
    /// <returns>What the write reported.</returns>
    public static ReturnedVersion ReadFrom(DbCommand command)
    {
        var reader = command.ExecuteReader();
        var returned = false;
        var version = 0u;

        try
        {
            returned = reader.FieldCount == 1 && reader.Read();

            if (returned)
            {
                version = reader.GetFieldValue<uint>(0);
            }
        }
        catch
        {
            // The read failed: that failure is the outcome, and a failed dispose must not replace it.
            DisposeQuietly(reader);

            throw;
        }

        // A failed dispose after a good read propagates: it is the statement's own outcome.
        reader.Dispose();

        return new ReturnedVersion(reader.RecordsAffected, returned, version);
    }

    /// <summary>Asynchronous <see cref="ReadFrom(DbCommand)"/>.</summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>What the write reported.</returns>
    public static async ValueTask<ReturnedVersion> ReadFromAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var returned = false;
        var version = 0u;

        try
        {
            returned =
                reader.FieldCount == 1
                && await reader.ReadAsync(cancellationToken).ConfigureAwait(false);

            if (returned)
            {
                version = reader.GetFieldValue<uint>(0);
            }
        }
        catch
        {
            await DisposeQuietlyAsync(reader).ConfigureAwait(false);

            throw;
        }

        await reader.DisposeAsync().ConfigureAwait(false);

        return new ReturnedVersion(reader.RecordsAffected, returned, version);
    }

    /// <summary>Tells whether the execution must read rows from a write.</summary>
    /// <param name="write">The write.</param>
    /// <param name="readsVersions">Whether the execution reads the versions writes return.</param>
    /// <returns>Whether its source reads its rows, or it returns a version to read.</returns>
    public static bool ReturnsRows(in PendingWrite write, bool readsVersions) =>
        write.Source is IReturnedRowsReader
        || (readsVersions && write.Source.ReturnsVersion(write.Kind));

    /// <summary>
    /// Runs a write that returns rows: the source's own, when it reads them, and otherwise the
    /// generated version.
    /// </summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="source">The source of the command's write.</param>
    /// <returns>What the write reported.</returns>
    public static ReturnedVersion ReadFrom(DbCommand command, WriteSource source) =>
        source is IReturnedRowsReader rows ? ReadRowsFrom(command, rows) : ReadFrom(command);

    /// <summary>Asynchronous <see cref="ReadFrom(DbCommand, WriteSource)"/>.</summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="source">The source of the command's write.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>What the write reported.</returns>
    public static ValueTask<ReturnedVersion> ReadFromAsync(
        DbCommand command,
        WriteSource source,
        CancellationToken cancellationToken
    ) =>
        source is IReturnedRowsReader rows
            ? ReadRowsFromAsync(command, rows, cancellationToken)
            : ReadFromAsync(command, cancellationToken);

    /// <summary>
    /// Runs a write whose source reads the rows it returns.
    /// </summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="source">The source of the command's write.</param>
    /// <returns>The rows affected; the rows count as returned and hold no version.</returns>
    private static ReturnedVersion ReadRowsFrom(DbCommand command, IReturnedRowsReader source)
    {
        var reader = command.ExecuteReader();

        try
        {
            source.ReadRows(reader);
        }
        catch
        {
            DisposeQuietly(reader);

            throw;
        }

        reader.Dispose();

        return new ReturnedVersion(reader.RecordsAffected, Returned: true, Version: 0);
    }

    /// <summary>Asynchronous <see cref="ReadRowsFrom"/>.</summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="source">The source of the command's write.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The rows affected; the rows count as returned and hold no version.</returns>
    private static async ValueTask<ReturnedVersion> ReadRowsFromAsync(
        DbCommand command,
        IReturnedRowsReader source,
        CancellationToken cancellationToken
    )
    {
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await source.ReadRowsAsync(reader, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DisposeQuietlyAsync(reader).ConfigureAwait(false);

            throw;
        }

        await reader.DisposeAsync().ConfigureAwait(false);

        return new ReturnedVersion(reader.RecordsAffected, Returned: true, Version: 0);
    }

    private static void DisposeQuietly(DbDataReader reader)
    {
        try
        {
            reader.Dispose();
        }
        catch
        {
            // Best-effort: the read's own failure is about to propagate.
        }
    }

    private static async ValueTask DisposeQuietlyAsync(DbDataReader reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // See DisposeQuietly.
        }
    }
}
