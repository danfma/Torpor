using System;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;
using Torpor.Diagnostics;

namespace Torpor.Sessions.Connections;

/// <summary>
/// The connection and transaction of a session the application supplied (ADR-0018). Both count as
/// opened and active from the start, so every execution enlists in the application's transaction
/// and the "no longer open" check guards the connection. Torpor never opens, closes, commits,
/// rolls back or disposes either: disposing this object only drops its references to them.
/// </summary>
internal sealed class SuppliedConnection : SessionConnection
{
    private readonly DbConnection _supplied;

    /// <summary>Creates the connection of a session over what the application supplied.</summary>
    /// <param name="connection">The application's open connection.</param>
    /// <param name="transaction">The application's active transaction on that connection.</param>
    /// <param name="observer">What the factory reports its statements through; none by default.</param>
    public SuppliedConnection(
        DbConnection connection,
        DbTransaction transaction,
        StatementObserver? observer = null
    )
        : base(connection, transaction, opened: true, observer ?? StatementObserver.Off) =>
        _supplied = connection;

    // The application's data source is not known, so the connection stands for it.
    public override object ArraySupportKey => _supplied;

    public override bool SharesArraySupport => false;

    public override void Dispose() => _ = Detached();

    public override ValueTask DisposeAsync()
    {
        _ = Detached();

        return ValueTask.CompletedTask;
    }

    protected override DbConnection CreateConnection() =>
        throw new UnreachableException("A supplied connection exists from its construction.");
}
