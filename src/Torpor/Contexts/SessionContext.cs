using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Contexts;

/// <summary>
/// The base class of a generated session context (ADR-0023, Decision 1): a facade over an
/// <see cref="ISession"/> that gives one typed repository per aggregate listed with
/// <see cref="AggregateAttribute"/>. The generator adds this base class, a public constructor
/// taking the session and the repository properties to the partial class that carries the
/// attributes.
/// </summary>
/// <remarks>
/// <para>
/// The context adds no semantics: every member is a call that could be written against
/// <see cref="Session"/>. The unit of work, the identity map, <see cref="ISession.FlushMode"/>,
/// transactions and failures are the session's.
/// </para>
/// <para>
/// The context does not own the session. It is not disposable and never disposes, closes, flushes
/// or discards the session it was given: whoever opened the session ends it. Two contexts over one
/// session share its unit of work.
/// </para>
/// </remarks>
public abstract class SessionContext
{
    /// <summary>Creates a context over a session, which stays owned by the caller.</summary>
    /// <param name="session">The session every member of the context forwards to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    protected SessionContext(ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        Session = session;
    }

    /// <summary>Gets the session the context forwards to: the way to the rest of the session API.</summary>
    public ISession Session { get; }

    /// <summary>Writes the session's pending changes; see <see cref="ISession.Flush"/>.</summary>
    public void Flush() => Session.Flush();

    /// <summary>Writes the session's pending changes asynchronously; see <see cref="ISession.FlushAsync"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every change is written.</returns>
    public ValueTask FlushAsync(CancellationToken cancellationToken = default) =>
        Session.FlushAsync(cancellationToken);

    /// <summary>Begins a transaction of the session; see <see cref="ISession.BeginTransaction"/>.</summary>
    /// <returns>The session's transaction.</returns>
    public ISessionTransaction BeginTransaction() => Session.BeginTransaction();

    /// <summary>Begins a transaction of the session asynchronously; see <see cref="ISession.BeginTransactionAsync"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The session's transaction.</returns>
    public ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    ) => Session.BeginTransactionAsync(cancellationToken);
}
