using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// The server processes behind one scenario's connections, found by the scenario's own
/// <c>application_name</c>, queried and terminated with plain Npgsql outside the session under test.
/// </summary>
internal sealed class ServerBackends
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly string _applicationName;

    public ServerBackends(NpgsqlDataSource dataSource, string applicationName)
    {
        _dataSource = dataSource;
        _applicationName = applicationName;
    }

    /// <summary>Counts the scenario's connections the server holds.</summary>
    /// <returns>The number of backends.</returns>
    public async Task<long> CountAsync()
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE application_name = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _applicationName });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// Terminates every backend of the scenario, as an administrator or a failover would, and
    /// waits up to five seconds for each to exit, so the next statement finds it gone.
    /// </summary>
    /// <returns>A task that completes when the backends exited.</returns>
    public async Task TerminateAsync()
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT pg_terminate_backend(pid, 5000) FROM pg_stat_activity WHERE application_name = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _applicationName });

        await command.ExecuteNonQueryAsync();
    }
}
