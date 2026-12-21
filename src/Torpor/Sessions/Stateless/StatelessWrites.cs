using System;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of one call of a stateless session (ADR-0033, Decision 4), as the write executions see
/// them: a <see cref="WriteSource"/> whose <see cref="PendingWrite"/> is the element of the call at
/// <see cref="PendingWrite.Index"/>, the same <see cref="PendingWrite.Kind"/> for every element. It
/// holds what the call gives it only while the call runs, and nothing is pending between calls.
/// </summary>
internal abstract class StatelessWrites : WriteSource
{
    private WriteKind _kind;

    /// <summary>Gets how many elements the current call writes; zero when no call is running.</summary>
    public abstract int Count { get; }

    /// <summary>
    /// Gets whether the source holds nothing: no element, no returned version, no call. True between
    /// calls, successful or failed; for tests only, as the one seam of the write sources.
    /// </summary>
    public abstract bool IsIdle { get; }

    /// <summary>
    /// Gets whether the call's statement was sent and what it did cannot be told: the provider reported
    /// no row count for a checked write. Unlike a stale write (no row, a known outcome), it may have
    /// applied.
    /// </summary>
    public abstract bool OutcomeUnknown { get; }

    /// <summary>Gets whether this source can run a multi-row update as one column-array statement on <paramref name="dataSource"/>.</summary>
    /// <param name="dataSource">The data source executing the call.</param>
    public virtual bool CanExecuteColumnArrayUpdate(DbDataSource dataSource) => false;

    /// <summary>Gets the kind of every write of the current call.</summary>
    public WriteKind Kind => _kind;

    /// <summary>Gets the write of an element of the current call.</summary>
    /// <param name="index">The element's position in the call, from zero.</param>
    /// <returns>The write.</returns>
    public PendingWrite WriteAt(int index) => new(this, index, _kind, ChangesOf(_kind));

    /// <summary>Disables column-array updates for this entity on <paramref name="dataSource"/>.</summary>
    /// <param name="dataSource">The data source whose driver rejected column-array binding locally.</param>
    public virtual void DisableColumnArrayUpdateFor(DbDataSource dataSource) { }

    /// <summary>Populates <paramref name="command"/> with the column-array update SQL and pooled column slices.</summary>
    /// <param name="command">The command to prepare.</param>
    /// <param name="arrayBinder">The column-array binder receiving each slice.</param>
    /// <param name="binder">The parameter binder for the optional scalar tenant.</param>
    /// <returns>A lease owning the rented column slices.</returns>
    public virtual ColumnSliceLease PrepareColumnArrayUpdate(
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    ) => throw new NotSupportedException();

    /// <summary>Verifies and records the generated version returned for input row <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based input row index.</param>
    /// <param name="version">The database-generated version returned for that row.</param>
    public virtual void RecordColumnArrayReturnedVersion(int index, uint version) =>
        throw new NotSupportedException();

    /// <summary>Builds the missing-version exception for a column-array update that did not return a version column.</summary>
    /// <param name="affected">The number of matched rows read before the failure.</param>
    /// <returns>The exception to throw.</returns>
    public virtual Exception MissingColumnArrayVersion(int affected) =>
        throw new NotSupportedException();

    /// <summary>Builds and records telemetry for the stale-object exception at input row <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based input row index.</param>
    /// <returns>The exception to throw.</returns>
    public virtual Exception StaleAt(int index) => throw new NotSupportedException();

    /// <summary>
    /// Moves the held entities to what the database now holds, once the statements succeeded and the
    /// implicit transaction, if the call began one, committed: the one place a version is advanced or
    /// accepted, for every element of the call.
    /// </summary>
    public abstract void Accept();

    /// <summary>Drops everything the call held, successful or not; the source holds no entity afterwards.</summary>
    public abstract void Release();

    /// <summary>Starts a call of one kind, over the elements the closed source holds.</summary>
    /// <param name="kind">The kind of every write of the call.</param>
    protected void Start(WriteKind kind) => _kind = kind;

    /// <summary>Forgets the call's kind; the closed source drops what it held.</summary>
    protected void End() => _kind = WriteKind.None;

    /// <summary>Gets the columns an update of this type sets, and nothing for any other kind.</summary>
    /// <param name="kind">The kind of the call's writes.</param>
    /// <returns>The columns of <see cref="PendingWrite.Changes"/>.</returns>
    protected abstract ColumnSet ChangesOf(WriteKind kind);
}
