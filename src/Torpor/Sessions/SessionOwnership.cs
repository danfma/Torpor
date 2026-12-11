using System;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// Who owns the connection and the transaction of a session (ADR-0018, Decision 6): chosen once,
/// by whoever opens the session, so no member of the session asks whether the connection is
/// supplied. <see cref="Session"/> calls both members once, at construction.
/// </summary>
internal abstract class SessionOwnership
{
    /// <summary>Gives the session its connection.</summary>
    /// <param name="provider">The provider the session talks to.</param>
    /// <param name="observer">What the factory reports its statements through (ADR-0028).</param>
    /// <returns>The connection; the session disposes it.</returns>
    public abstract SessionConnection Connect(
        DatabaseProvider provider,
        StatementObserver observer
    );

    /// <summary>Gives the session the user's transaction it starts in, if the application began one.</summary>
    /// <param name="discardSession">Makes the session refuse every later call except dispose.</param>
    /// <returns>The transaction, or <see langword="null"/> when the user has none yet.</returns>
    public abstract IUserTransaction? InitialTransaction(Action discardSession);
}
