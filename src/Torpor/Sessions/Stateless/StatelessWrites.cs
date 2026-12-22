using Torpor.Sessions.Writes;
using Torpor.Sql;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of one call of a stateless session (ADR-0033, Decision 4), as the write executions see
/// them: a <see cref="WriteSource"/> whose <see cref="PendingWrite"/> is the element of the call at
/// <see cref="PendingWrite.Index"/>, the same <see cref="PendingWrite.Kind"/> for every element. It
/// holds what the call gives it only while the call runs, and nothing is pending between calls.
/// </summary>
internal abstract class StatelessWrites : WriteSource, IStatelessAdmission
{
    private WriteKind _kind;

    /// <inheritdoc />
    public StatelessWrites Target => this;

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

    /// <summary>Gets the kind of every write of the current call.</summary>
    public WriteKind Kind => _kind;

    /// <summary>
    /// Gets whether the call's writes run different statement texts that must commit together, so the
    /// call runs as inside a transaction (ADR-0034, §3.4: a mixed-subtype insert).
    /// </summary>
    public virtual bool NeedsTransaction => false;

    /// <summary>Gets the write of an element of the current call.</summary>
    /// <param name="index">The element's position in the call, from zero.</param>
    /// <returns>The write.</returns>
    public PendingWrite WriteAt(int index) => new(this, index, _kind, ChangesOf(_kind));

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
