using System;
using System.Diagnostics;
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

    /// <summary>
    /// Waits until one of the scenario's backends is running a statement that starts with
    /// <paramref name="statementStart"/>, so a cancellation is sent while the server executes it,
    /// not on a timer that may fire before the statement arrives. Polls every 20 ms, for at most
    /// ten seconds.
    /// </summary>
    /// <param name="statementStart">The beginning of the statement's text.</param>
    /// <returns>A task that completes once the statement runs.</returns>
    /// <exception cref="TimeoutException">The statement did not start within ten seconds.</exception>
    public async Task WaitUntilRunningAsync(string statementStart)
    {
        var deadline = Stopwatch.StartNew();

        while (!await IsRunningAsync(statementStart))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException($"No backend started '{statementStart}' within 10 s.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }
    }

    private async Task<bool> IsRunningAsync(string statementStart)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT count(*) FROM pg_stat_activity "
                + "WHERE application_name = $1 AND state = 'active' AND starts_with(query, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _applicationName });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = statementStart });

        return (long)(await command.ExecuteScalarAsync())! > 0;
    }
}
