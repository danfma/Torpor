using System;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// The session that owns its connection and begins its own transactions: every session
/// <see cref="SessionFactory"/> opens without a supplied connection. Stateless, so one instance
/// serves every session.
/// </summary>
internal sealed class OwnedBySession : SessionOwnership
{
    /// <summary>Gets the instance every owned session shares.</summary>
    public static OwnedBySession Instance { get; } = new();

    private OwnedBySession() { }

    public override SessionConnection Connect(DatabaseProvider provider) =>
        new OwnedConnection(provider.DataSource);

    public override IUserTransaction? InitialTransaction(Action discardSession) => null;
}
