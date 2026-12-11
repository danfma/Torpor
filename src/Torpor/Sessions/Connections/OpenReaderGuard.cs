using System;

namespace Torpor.Sessions.Connections;

/// <summary>
/// Records that a statement of the session is executing (ADR-0006, Decision 11): a query from
/// before its first driver call until its reader closed, and a flush while it writes. While one
/// is, a statement execution, a <c>Get</c> miss, a flush, beginning, committing, rolling back or
/// disposing an active transaction, and disposing the session throw before any I/O, so a converter
/// that calls back into the session cannot touch the running call's connection or transaction. Identity-map hits, <c>Add</c> and <c>FlushMode</c> need no connection and stay
/// allowed.
/// </summary>
/// <remarks>
/// <para>
/// A mutable struct held in a field of <see cref="SessionConnection"/>, its owner, and reached by
/// reference through <see cref="SessionConnection.Guard"/>, so it adds no allocation per session.
/// </para>
/// <para>
/// Phase 5 slice B brings forward only the state and the checks. Slice C adds what streaming
/// needs: the open reader itself, and the forced <c>Close</c>/<c>CloseAsync</c> of a dispose.
/// </para>
/// </remarks>
internal struct OpenReaderGuard
{
    private bool _executing;

    /// <summary>Records that a statement starts executing.</summary>
    /// <exception cref="InvalidOperationException">Another statement is executing.</exception>
    public void Enter()
    {
        ThrowIfReading();
        _executing = true;
    }

    /// <summary>Gets whether a statement is executing, for what may run only between statements (ADR-0031, Decision 6).</summary>
    public readonly bool IsExecuting => _executing;

    /// <summary>Records that the executing statement ended: its reader closed, or it failed.</summary>
    public void Exit() => _executing = false;

    /// <summary>Throws when a statement is executing.</summary>
    /// <exception cref="InvalidOperationException">A statement is executing.</exception>
    public readonly void ThrowIfReading()
    {
        if (_executing)
        {
            throw new InvalidOperationException(
                "A statement of this session is still executing (a query result being read, or a flush being written): finish it before running another statement, flushing, disposing, or beginning or ending a transaction."
            );
        }
    }
}
