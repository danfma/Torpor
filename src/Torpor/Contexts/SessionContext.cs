using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Contexts;

/// <summary>
/// The base of a generated session context: a facade over one <see cref="ISession"/>, which it
/// does not own (design spike). The generated part adds one typed repository per
/// <see cref="AggregateAttribute"/>. Spike: not a supported API.
/// </summary>
public abstract class SessionContext
{
    /// <summary>Initializes a new instance of the <see cref="SessionContext"/> class.</summary>
    /// <param name="session">The session every repository of the context works in.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    protected SessionContext(ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        Session = session;
    }

    /// <summary>Gets the session the context is a facade over: the escape hatch to the full API.</summary>
    public ISession Session { get; }

    /// <summary>Writes the pending changes of the unit of work, as <see cref="ISession.FlushAsync"/>.</summary>
    /// <param name="cancellationToken">Cancels the flush.</param>
    /// <returns>A task that completes when the changes are written.</returns>
    public ValueTask FlushAsync(CancellationToken cancellationToken = default) =>
        Session.FlushAsync(cancellationToken);

    /// <summary>Begins an explicit transaction, as <see cref="ISession.BeginTransactionAsync"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The transaction.</returns>
    public ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    ) => Session.BeginTransactionAsync(cancellationToken);
}
