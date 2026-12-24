using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Diagnostics;

namespace Torpor.Sessions.Connections;

/// <summary>
/// The connection of a session that owns it: created from the provider's data source on first use,
/// opened by the first execution, and disposed, with the transaction still attached, when the
/// session is.
/// </summary>
internal sealed class OwnedConnection : SessionConnection
{
    private readonly DbDataSource _dataSource;

    /// <summary>Creates the connection of a session over a data source.</summary>
    /// <param name="dataSource">The provider's data source.</param>
    /// <param name="observer">What the factory reports its statements through; none by default.</param>
    public OwnedConnection(DbDataSource dataSource, StatementObserver? observer = null)
        : base(
            connection: null,
            transaction: null,
            opened: false,
            observer ?? StatementObserver.Off
        ) => _dataSource = dataSource;

    public override object ArraySupportKey => _dataSource;

    public override bool SharesArraySupport => true;

    public override void Dispose()
    {
        var (transaction, connection) = Detached();

        try
        {
            transaction?.Dispose();
        }
        finally
        {
            connection?.Dispose();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        var (transaction, connection) = Detached();

        try
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    protected override DbConnection CreateConnection() => _dataSource.CreateConnection();
}
