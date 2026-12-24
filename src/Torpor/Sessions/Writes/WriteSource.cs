using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Writes;

/// <summary>
/// What a write execution calls on each <see cref="PendingWrite"/> it sends: prepare its command,
/// say whether it returns a generated version, and check what the statement did. A source knows
/// where its writes come from (the tracked entries of a flush) and how to find the entity of one;
/// the executions know nothing else about it. The first four members are abstract: a source that has
/// nothing to check or to return says so itself, so no default can hide a missing check.
/// </summary>
internal abstract class WriteSource
{
    /// <summary>
    /// Binds the parameters of a pending write and returns its statement, for a command or for one
    /// command of a batch alike.
    /// </summary>
    /// <param name="write">The write this source produced.</param>
    /// <param name="parameters">The parameters of a new command, still empty.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    /// <returns>The statement, to set as the command's text.</returns>
    public abstract string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    );

    /// <summary>
    /// Throws <see cref="StaleObjectStateException"/> when a write the execution sent affected no row
    /// and <see cref="WriteKindExtensions.ChecksRows"/> holds for it, and an <see cref="InvalidOperationException"/> when
    /// the provider reported no row count (a negative one) for such a write; otherwise does nothing.
    /// </summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="affected">The rows the statement affected.</param>
    /// <exception cref="StaleObjectStateException">The checked write found no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The provider did not report affected rows for the checked write (a contract violation).
    /// </exception>
    public abstract void VerifyAffected(in PendingWrite write, int affected);

    /// <summary>
    /// Tells whether a write returns the generated version it stored (<c>RETURNING</c>): an insert or
    /// an update of a type with a generated version (ADR-0016). A delete returns nothing.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> if the execution must read a version for this kind.</returns>
    public abstract bool ReturnsVersion(WriteKind kind);

    /// <summary>
    /// Takes the outcome of a write for which <see cref="ReturnsVersion"/> holds, after
    /// <see cref="VerifyAffected"/> for the same write, so a stale update has already thrown. It keeps the
    /// returned version until the writes are accepted.
    /// </summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="affected">The rows the statement affected.</param>
    /// <param name="returned">Whether the statement returned a row with exactly one field.</param>
    /// <param name="version">The version in that row.</param>
    /// <exception cref="InvalidOperationException">The write returned no version (a contract violation).</exception>
    public abstract void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    );

    /// <summary>
    /// Reads the result set of a write for which <see cref="ReturnsVersion"/> holds. By default it is
    /// the generated version: one row of one field. A source whose statement returns something else
    /// reads it here, and checks it in <see cref="VerifyAffected"/>.
    /// </summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="reader">The reader, at the write's result set.</param>
    /// <returns>What was returned.</returns>
    public virtual ReturnedRow ReadReturned(in PendingWrite write, DbDataReader reader)
    {
        var returned = reader.FieldCount == 1 && reader.Read();

        return new ReturnedRow(returned, returned ? reader.GetFieldValue<uint>(0) : 0);
    }

    /// <summary>Asynchronous <see cref="ReadReturned"/>.</summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="reader">The reader, at the write's result set.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>What was returned.</returns>
    public virtual async ValueTask<ReturnedRow> ReadReturnedAsync(
        PendingWrite write,
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        var returned =
            reader.FieldCount == 1
            && await reader.ReadAsync(cancellationToken).ConfigureAwait(false);

        return new ReturnedRow(returned, returned ? reader.GetFieldValue<uint>(0) : 0);
    }
}
