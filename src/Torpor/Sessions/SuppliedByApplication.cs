using System;
using System.Data.Common;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// The session over a connection and a transaction the application supplied: one per supplied
/// <c>OpenSession()</c> (ADR-0018, Decision 6).
/// </summary>
internal sealed class SuppliedByApplication(DbConnection connection, DbTransaction transaction)
    : SessionOwnership
{
    public override SessionConnection Connect(
        DatabaseProvider provider,
        StatementObserver observer
    ) => new SuppliedConnection(connection, transaction, observer);

    public override IUserTransaction? InitialTransaction(Action discardSession) =>
        new SuppliedTransaction(discardSession);
}
