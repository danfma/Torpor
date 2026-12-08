using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Writes;

/// <summary>
/// How one flush sends its pending writes: one statement in autocommit, one command per write in a
/// transaction, or one batch, atomic on its own or in a transaction.
/// <see cref="WriteExecutionFactory"/> picks one per flush. Each is a stateless singleton; the
/// session it writes for comes in as an <see cref="IWriteTarget"/>.
/// </summary>
/// <remarks>
/// An execution sends the writes and settles what only it knows about a failure (whether a write
/// outside any transaction was sent). The session reverts the writes, rolls the implicit
/// transaction back if one began, commits it and accepts the writes once the whole flush succeeded.
/// </remarks>
internal abstract class WriteExecution
{
    /// <summary>
    /// Gets the execution that sends the same commands as this one and also reads the versions
    /// the database generates and the writes return (ADR-0015, Decision 4). The reading instance
    /// returns itself. <see cref="WriteExecutionFactory"/> picks it only for a flush that writes a
    /// generated-version entity, so every other flush runs the plain execution unchanged.
    /// </summary>
    public abstract WriteExecution ReadingVersions { get; }

    /// <summary>Sends the flush's writes, starting with the one already found.</summary>
    /// <param name="target">The session being flushed.</param>
    /// <param name="writes">
    /// The cursor that found <paramref name="first"/>; it finds the others.
    /// </param>
    /// <param name="first">The first write, which <paramref name="writes"/> returned last.</param>
    public abstract void Execute(
        IWriteTarget target,
        ref PendingWriteCursor writes,
        in PendingWrite first
    );

    /// <summary>
    /// Sends the flush's writes asynchronously, starting with the one already found.
    /// </summary>
    /// <param name="target">The session being flushed.</param>
    /// <param name="writes">
    /// The cursor that found <paramref name="first"/>; it finds the others.
    /// </param>
    /// <param name="first">The first write, which <paramref name="writes"/> returned last.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every write is sent.</returns>
    public abstract ValueTask ExecuteAsync(
        IWriteTarget target,
        PendingWriteCursor writes,
        PendingWrite first,
        CancellationToken cancellationToken
    );

    /// <summary>Prepares a write into a new command.</summary>
    protected static void Prepare(
        DbCommand command,
        in PendingWrite write,
        IParameterBinder binder
    ) => command.CommandText = write.Tracker.PrepareWrite(write, command.Parameters, binder);

    /// <summary>
    /// Adds one command per write to a new batch, from <paramref name="first"/> to the last write
    /// <paramref name="writes"/> finds. CPU only, so the sync and async executions share it.
    /// </summary>
    /// <returns>The writes whose outcome the execution looks at once the batch ran.</returns>
    protected static BatchWriteChecks Fill(
        DbBatch batch,
        IParameterBinder binder,
        ref PendingWriteCursor writes,
        in PendingWrite first,
        bool readsVersions
    )
    {
        var checks = default(BatchWriteChecks);
        var write = first;

        do
        {
            var command = batch.CreateBatchCommand();

            command.CommandText = write.Tracker.PrepareWrite(write, command.Parameters, binder);
            checks.Note(batch.BatchCommands.Count, write, readsVersions);
            batch.BatchCommands.Add(command);
            write = writes.Next();
        } while (write.Exists);

        return checks;
    }

    /// <summary>
    /// Runs a write that returns its version (<c>RETURNING</c>) and reads what it returned: whether a
    /// row came back, and the version in it. The rows the statement affected are read after the
    /// reader is disposed, where the driver has them.
    /// </summary>
    protected static ReturnedVersion ReadReturned(DbCommand command)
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
        finally
        {
            reader.Dispose();
        }

        return new ReturnedVersion(reader.RecordsAffected, returned, version);
    }

    /// <summary>Asynchronous <see cref="ReadReturned"/>.</summary>
    protected static async ValueTask<ReturnedVersion> ReadReturnedAsync(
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
        finally
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }

        return new ReturnedVersion(reader.RecordsAffected, returned, version);
    }

    /// <summary>
    /// Checks a write that returned its version, after its affected rows: a stale write has already
    /// thrown by then, so a missing version is a different failure.
    /// </summary>
    protected static void VerifyReturned(in PendingWrite write, in ReturnedVersion outcome)
    {
        write.Tracker.VerifyAffected(write, outcome.Affected);
        write.Tracker.VerifyReturnedVersion(
            write,
            outcome.Affected,
            outcome.Returned,
            outcome.Version
        );
    }

    /// <summary>
    /// Disposes a command or batch whose outcome is already decided, ignoring a failure to do so.
    /// </summary>
    protected static void DisposeQuietly(IDisposable statement)
    {
        try
        {
            statement.Dispose();
        }
        catch
        {
            // Best-effort: by now the outcome is decided (the write applied, or its exception is
            // about to propagate). A failed dispose must neither replace that exception nor make
            // a write that applied look failed, which would invite a retry that duplicates rows.
            // The connection is released when the session is disposed.
        }
    }

    /// <summary>
    /// Disposes a command or batch whose outcome is already decided, asynchronously, ignoring a
    /// failure to do so.
    /// </summary>
    protected static async ValueTask DisposeQuietlyAsync(IAsyncDisposable statement)
    {
        try
        {
            await statement.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // See DisposeQuietly.
        }
    }
}

/// <summary>What a write that returns its version reported: the rows it affected, and the version.</summary>
/// <param name="Affected">The rows the statement affected.</param>
/// <param name="Returned">Whether a row came back with exactly one field.</param>
/// <param name="Version">The version in that row; 0 when none came back.</param>
internal readonly record struct ReturnedVersion(int Affected, bool Returned, uint Version);
