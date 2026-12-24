using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// What a write that returns its version reported (ADR-0016, Decision 4): the rows it affected,
/// whether a row with exactly one field came back, and the version in it.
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
    /// <param name="write">The write of the command, whose source reads the rows.</param>
    /// <returns>What the write reported.</returns>
    public static ReturnedVersion ReadFrom(DbCommand command, in PendingWrite write)
    {
        var reader = command.ExecuteReader();
        var row = default(ReturnedRow);

        try
        {
            row = write.Source.ReadReturned(write, reader);
        }
        catch
        {
            // The read failed: that failure is the outcome, and a failed dispose must not replace it.
            DisposeQuietly(reader);

            throw;
        }

        // A failed dispose after a good read propagates: it is the statement's own outcome.
        reader.Dispose();

        return new ReturnedVersion(reader.RecordsAffected, row.Returned, row.Version);
    }

    /// <summary>Asynchronous <see cref="ReadFrom"/>.</summary>
    /// <param name="command">The prepared command.</param>
    /// <param name="write">The write of the command, whose source reads the rows.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>What the write reported.</returns>
    public static async ValueTask<ReturnedVersion> ReadFromAsync(
        DbCommand command,
        PendingWrite write,
        CancellationToken cancellationToken
    )
    {
        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var row = default(ReturnedRow);

        try
        {
            row = await write
                .Source.ReadReturnedAsync(write, reader, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            await DisposeQuietlyAsync(reader).ConfigureAwait(false);

            throw;
        }

        await reader.DisposeAsync().ConfigureAwait(false);

        return new ReturnedVersion(reader.RecordsAffected, row.Returned, row.Version);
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
