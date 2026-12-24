using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Writes;

/// <summary>
/// How one flush sends its pending writes: one statement in autocommit, one command per write in a
/// transaction, or one batch, atomic on its own or in a transaction.
/// <see cref="WriteExecutionFactory"/> picks one per flush. Each is a stateless singleton; the
/// session it writes for comes in as an <see cref="IWriteTarget"/>.
/// </summary>
/// <typeparam name="TWrites">
/// The cursor that walks the writes, a struct. It is a parameter of the class, not of
/// <c>Execute</c>, for simplicity and to keep a generic virtual method out of Native AOT, which
/// looks one up at run time. This was chosen without measuring the generic virtual call. A closed
/// class has ordinary virtual methods, at the price of one set of singletons per cursor type.
/// </typeparam>
/// <remarks>
/// An execution sends the writes and settles what only it knows about a failure (whether a write
/// outside any transaction was sent). The session reverts the writes, rolls the implicit
/// transaction back if one began, commits it and accepts the writes once the whole flush succeeded.
/// </remarks>
internal abstract class WriteExecution<TWrites>
    where TWrites : struct, IPendingWrites
{
    /// <summary>
    /// Gets the execution that sends the same commands as this one and also reads the versions
    /// the database generates and the writes return (ADR-0016, Decision 4). The reading instance
    /// returns itself. <see cref="WriteExecutionFactory"/> picks it only for a flush that writes a
    /// generated-version entity, so every other flush runs the plain execution unchanged.
    /// </summary>
    public abstract WriteExecution<TWrites> ReadingVersions { get; }

    /// <summary>Sends the flush's writes, starting with the one already found.</summary>
    /// <param name="target">The session being flushed.</param>
    /// <param name="writes">
    /// The cursor that found <paramref name="first"/>; it finds the others.
    /// </param>
    /// <param name="first">The first write, which <paramref name="writes"/> returned last.</param>
    public abstract void Execute(IWriteTarget target, ref TWrites writes, in PendingWrite first);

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
        TWrites writes,
        PendingWrite first,
        CancellationToken cancellationToken
    );

    /// <summary>Prepares a write into a new command.</summary>
    protected static void Prepare(
        DbCommand command,
        in PendingWrite write,
        IParameterBinder binder
    ) => command.CommandText = write.Source.PrepareWrite(write, command.Parameters, binder);

    /// <summary>
    /// Adds one command per write to a new batch, from <paramref name="first"/> to the end of the
    /// guard phase when <paramref name="first"/> is an owner guard (ADR-0024), or to the last write
    /// <paramref name="writes"/> finds. CPU only, so the sync and async executions share it.
    /// </summary>
    /// <param name="batch">The batch to fill.</param>
    /// <param name="binder">The provider's parameter binder.</param>
    /// <param name="writes">The cursor that finds the writes after <paramref name="first"/>.</param>
    /// <param name="first">The first write of the batch.</param>
    /// <param name="readsVersions">Whether the execution reads the versions writes return.</param>
    /// <param name="next">
    /// The write that ended the batch, found and marked but not added: the first of the next batch,
    /// or <c>default</c> when no write is left.
    /// </param>
    /// <returns>The writes whose outcome the execution looks at once the batch ran.</returns>
    protected static BatchWriteChecks Fill(
        DbBatch batch,
        IParameterBinder binder,
        ref TWrites writes,
        in PendingWrite first,
        bool readsVersions,
        out PendingWrite next
    )
    {
        var checks = default(BatchWriteChecks);
        var write = first;

        try
        {
            do
            {
                var command = batch.CreateBatchCommand();

                command.CommandText = write.Source.PrepareWrite(write, command.Parameters, binder);

                checks.Note(batch.BatchCommands.Count, write, readsVersions);
                batch.BatchCommands.Add(command);
                write = writes.Next();
            } while (write.Exists && !EndsGuardPhase(first, write));
        }
        catch
        {
            // A converter or the cursor threw: nobody else owns what was remembered so far.
            checks.Release();

            throw;
        }

        next = write;

        return checks;
    }

    /// <summary>
    /// Whether <paramref name="next"/> is the first write after the guard phase of a batch that
    /// started with a guard: the guards are sent and verified before the rest is filled.
    /// </summary>
    private static bool EndsGuardPhase(in PendingWrite first, in PendingWrite next) =>
        first.Kind == WriteKind.VersionOnly && next.Kind != WriteKind.VersionOnly;

    /// <summary>
    /// Checks the outcome of every remembered write, then gives the rented array back whatever the
    /// outcome. Takes the owner's struct by reference so that it is the one emptied.
    /// </summary>
    protected static void VerifyAndRelease(ref BatchWriteChecks checks)
    {
        try
        {
            checks.Verify();
        }
        finally
        {
            checks.Release();
        }
    }

    /// <summary>
    /// Runs a batch whose writes return versions and reads them. A failed read is the outcome and a
    /// failed dispose must not replace it; a failed dispose after a good read propagates, as the
    /// batch's own outcome (the same rule as <see cref="ReturnedVersion.ReadFrom(DbCommand)"/>).
    /// </summary>
    protected static void ReadBatchVersions(DbBatch batch, in BatchWriteChecks checks)
    {
        var reader = batch.ExecuteReader();

        try
        {
            checks.ReadVersions(reader);
        }
        catch
        {
            DisposeQuietly(reader);

            throw;
        }

        reader.Dispose();
    }

    /// <summary>Asynchronous <see cref="ReadBatchVersions"/>.</summary>
    protected static async ValueTask ReadBatchVersionsAsync(
        DbBatch batch,
        BatchWriteChecks checks,
        CancellationToken cancellationToken
    )
    {
        var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await checks.ReadVersionsAsync(reader, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DisposeQuietlyAsync(reader).ConfigureAwait(false);

            throw;
        }

        await reader.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Checks a write that returned its version, after its affected rows: a stale write has already
    /// thrown by then, so a missing version is a different failure.
    /// </summary>
    protected static void VerifyReturned(in PendingWrite write, in ReturnedVersion outcome)
    {
        write.Source.VerifyAffected(write, outcome.Affected);

        // Rows a source reads itself hold no version.
        if (write.Source is IReturnedRowsReader)
        {
            return;
        }

        write.Source.VerifyReturnedVersion(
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
