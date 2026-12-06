using System;

namespace Torpor.Sessions;

/// <summary>
/// Records that a statement of the session is executing (ADR-0006, Decision 11): from before its
/// first driver call until its reader closed. While one is, a statement execution, a <c>Get</c>
/// miss, a flush, and beginning, committing or rolling back a transaction throw before any I/O, so
/// a converter that calls back into the session can never touch the running call's connection or
/// transaction. Identity-map hits, <c>Add</c> and <c>FlushMode</c> need no connection and stay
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

    /// <summary>Gets a value indicating whether a statement is executing.</summary>
    public readonly bool IsReading => _executing;

    /// <summary>Records that a statement starts executing.</summary>
    /// <exception cref="InvalidOperationException">Another statement is executing.</exception>
    public void Enter()
    {
        ThrowIfReading();
        _executing = true;
    }

    /// <summary>Records that the executing statement ended: its reader closed, or it failed.</summary>
    public void Exit() => _executing = false;

    /// <summary>Throws when a statement is executing.</summary>
    /// <exception cref="InvalidOperationException">A statement is executing.</exception>
    public readonly void ThrowIfReading()
    {
        if (_executing)
        {
            throw new InvalidOperationException(
                "A query result of this session is still being read: finish it before running another statement, flushing, or beginning or ending a transaction."
            );
        }
    }
}
