using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// What a session keeps about its user's transaction and its own lifetime (ADR-0006, Decisions 3 and
/// 10; ADR-0018, Decision 6): the transaction it runs in (its own, or the application's), whether it
/// was disposed or must be discarded, and the rules of beginning one, of ending one and of disposing.
/// Both <c>Session</c> and the stateless session hold one and keep their own policy: which outcome
/// discards them, whether a commit flushes first, and what they say when discarded.
/// </summary>
/// <remarks>
/// A mutable struct held in a field of its session and used in place, never copied: it is not an
/// extra object per session, but it makes the session object itself 8 bytes larger. It must not
/// implement an interface, because converting it to one boxes it and the box is a copy, so a change
/// of state would be lost. The session passes its connection and itself to the members that need
/// them, and an async member is split so that every change of state happens in a synchronous one.
/// </remarks>
internal struct SessionLifecycle
{
    private IUserTransaction? _current;
    private bool _disposed;
    private bool _discarded;

    /// <summary>Starts in the transaction the application supplied, if any.</summary>
    /// <param name="initial">The supplied transaction, or <see langword="null"/> when the user has none yet.</param>
    public SessionLifecycle(IUserTransaction? initial) => _current = initial;

    /// <summary>Gets the user's active transaction; <see langword="null"/> when there is none.</summary>
    public readonly IUserTransaction? Current => _current;

    /// <summary>Gets the lifecycle state: disposed, else discarded, else open.</summary>
    public readonly SessionState State =>
        _disposed ? SessionState.Closed
        : _discarded ? SessionState.Faulted
        : SessionState.Open;

    /// <summary>Gets whether the session was disposed.</summary>
    public readonly bool IsDisposed => _disposed;

    /// <summary>Gets whether the session must be discarded.</summary>
    public readonly bool IsDiscarded => _discarded;

    /// <summary>Makes the session refuse every later call except dispose.</summary>
    public void Discard() => _discarded = true;

    /// <summary>Throws when the session was disposed.</summary>
    /// <param name="session">The session, which the exception names.</param>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    public readonly void ThrowIfDisposed(object session) =>
        ObjectDisposedException.ThrowIf(_disposed, session);

    /// <summary>
    /// Refuses a transaction while a statement executes or while another is active, before anything
    /// is sent.
    /// </summary>
    /// <param name="connection">The session's connection.</param>
    /// <exception cref="InvalidOperationException">
    /// A statement is executing, a transaction is still active, or the session runs in the
    /// application's transaction.
    /// </exception>
    public readonly void EnsureCanBegin(SessionConnection connection)
    {
        connection.Guard.ThrowIfReading();
        _current?.RefuseBegin();
    }

    /// <summary>Begins a transaction that the session's commands join until it ends.</summary>
    /// <param name="owner">The session, told when the transaction ends.</param>
    /// <param name="connection">The session's connection.</param>
    /// <returns>The transaction.</returns>
    /// <exception cref="InvalidOperationException">See <see cref="EnsureCanBegin"/>.</exception>
    public SessionTransaction Begin(ITransactionOwner owner, SessionConnection connection)
    {
        EnsureCanBegin(connection);

        return Begun(owner, connection, connection.BeginTransaction());
    }

    /// <summary>
    /// Keeps a transaction the driver began as the user's: the second half of an async begin, after
    /// <see cref="EnsureCanBegin"/> and the driver call.
    /// </summary>
    /// <param name="owner">The session, told when the transaction ends.</param>
    /// <param name="connection">The session's connection.</param>
    /// <param name="driverTransaction">The driver's transaction.</param>
    /// <returns>The transaction.</returns>
    public SessionTransaction Begun(
        ITransactionOwner owner,
        SessionConnection connection,
        DbTransaction driverTransaction
    )
    {
        var transaction = new SessionTransaction(owner, connection, driverTransaction);

        _current = transaction;

        return transaction;
    }

    /// <summary>
    /// Detaches an ended transaction from the connection and forgets it when it is the user's, and
    /// discards the session when its policy says this outcome does.
    /// </summary>
    /// <param name="connection">The session's connection.</param>
    /// <param name="transaction">The transaction that ended.</param>
    /// <param name="discardsSession">Whether the session discards itself after this outcome.</param>
    public void Ended(
        SessionConnection connection,
        SessionTransaction transaction,
        bool discardsSession
    )
    {
        connection.Detach(transaction.Transaction);

        if (ReferenceEquals(_current, transaction))
        {
            _current = null;
        }

        if (discardsSession)
        {
            _discarded = true;
        }
    }

    /// <summary>
    /// Tells the user's transaction that a statement failed inside it, which may have been sent: its
    /// own becomes rollback-only, and the application's discards the session.
    /// </summary>
    public readonly void FailedInside() => _current?.FailedInside();

    /// <summary>
    /// Disposes the session's transaction and connection, once (a later call does nothing): refused
    /// while a statement executes, and never throwing from the transaction before the connection is
    /// disposed.
    /// </summary>
    /// <param name="connection">The session's connection.</param>
    /// <exception cref="InvalidOperationException">A statement is executing.</exception>
    public void Dispose(SessionConnection connection)
    {
        if (_disposed)
        {
            return;
        }

        // Refused while a statement executes (ADR-0006, Decision 11): disposing the connection and
        // the transactions under the running call would leave it committing or rolling back
        // disposed objects.
        connection.Guard.ThrowIfReading();
        _disposed = true;

        try
        {
            _current?.Dispose();
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <summary>
    /// Starts disposing the session asynchronously; see <see cref="Dispose"/>. The refusal and the
    /// state change happen before it returns, the disposal in the task.
    /// </summary>
    /// <param name="connection">The session's connection.</param>
    /// <returns>A task that completes when the transaction and the connection are disposed.</returns>
    public ValueTask DisposeAsync(SessionConnection connection)
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        connection.Guard.ThrowIfReading();
        _disposed = true;

        return DisposeAsync(_current, connection);
    }

    private static async ValueTask DisposeAsync(
        IUserTransaction? transaction,
        SessionConnection connection
    )
    {
        try
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
