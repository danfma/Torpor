using Torpor.Sessions.Writes;
using Torpor.Sql;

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
    private int _count;

    /// <summary>Gets how many elements the current call writes; zero when no call is running.</summary>
    public int Count => _count;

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

    /// <summary>Gets the write of an element of the current call.</summary>
    /// <param name="index">The element's position in the call, from zero.</param>
    /// <returns>The write.</returns>
    public PendingWrite WriteAt(int index) => new(this, index, _kind, ChangesOf(_kind));

    /// <summary>
    /// Throws when the collection of the call changed since it was admitted. Checked before the
    /// implicit transaction commits, so a change seen in time undoes the call.
    /// </summary>
    /// <exception cref="System.InvalidOperationException">The collection changed while the call ran.</exception>
    public abstract void EnsureUnchanged();

    /// <summary>
    /// Moves the held entities to what the database now holds, once the statements succeeded and the
    /// implicit transaction, if the call began one, committed: the one place a version is advanced or
    /// accepted, for every element of the call.
    /// </summary>
    public abstract void Accept();

    /// <summary>Drops everything the call held, successful or not; the source holds no entity afterwards.</summary>
    public abstract void Release();

    /// <summary>Starts a call of <paramref name="count"/> elements of one kind.</summary>
    /// <param name="kind">The kind of every write of the call.</param>
    /// <param name="count">The number of elements.</param>
    protected void Start(WriteKind kind, int count)
    {
        _kind = kind;
        _count = count;
    }

    /// <summary>Forgets the call's kind and size; the closed source drops what it held.</summary>
    protected void End()
    {
        _kind = WriteKind.None;
        _count = 0;
    }

    /// <summary>Gets the columns an update of this type sets, and nothing for any other kind.</summary>
    /// <param name="kind">The kind of the call's writes.</param>
    /// <returns>The columns of <see cref="PendingWrite.Changes"/>.</returns>
    protected abstract ColumnSet ChangesOf(WriteKind kind);
}
