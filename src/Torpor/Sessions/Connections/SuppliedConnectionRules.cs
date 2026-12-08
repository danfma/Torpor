using System;
using System.Data;
using System.Data.Common;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Connections;

/// <summary>The checks a supplied connection and transaction pass before a session exists (ADR-0018, Decision 2).</summary>
internal static class SuppliedConnectionRules
{
    /// <summary>Throws unless the connection is the provider's, open, and the transaction's own.</summary>
    /// <param name="provider">The provider the session talks to.</param>
    /// <param name="connection">The application's connection.</param>
    /// <param name="transaction">The application's transaction.</param>
    /// <exception cref="InvalidOperationException">A check failed; the message says which.</exception>
    public static void EnsureUsable(
        DatabaseProvider provider,
        DbConnection connection,
        DbTransaction transaction
    )
    {
        if (!provider.IsConnectionOf(connection))
        {
            throw new InvalidOperationException(
                "The supplied connection is not a connection of the factory's provider: its type differs from the connections the provider's data source creates (a wrapped connection, such as a profiler's, is refused)."
            );
        }

        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException(
                "The supplied connection must be open: Torpor never opens a connection it did not create."
            );
        }

        if (!ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException(
                "The supplied transaction does not belong to the supplied connection, or it has already completed (a completed transaction no longer reports its connection)."
            );
        }
    }
}
