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
    /// Opens a dedicated data source with a unique <c>application_name</c> and returns the matching
    /// <see cref="ServerBackends"/> handle for querying only its server backends.
    /// </summary>
    internal static (NpgsqlDataSource DataSource, ServerBackends Backends) OpenDataSource(
        ScenarioDatabase database,
        string prefix
    )
    {
        var applicationName = $"{prefix}-{Guid.NewGuid():N}";
        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            ApplicationName = applicationName,
        }.ConnectionString;
        var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString).EnableArrays().Build();

        return (dataSource, new ServerBackends(database.DataSource, applicationName));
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
    public Task WaitUntilRunningAsync(string statementStart) =>
        WaitUntilActivityAsync(
            "state = 'active'",
            statementStart,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(20),
            "started"
        );

    /// <summary>
    /// Waits until one of this handle's backends is waiting on a row/relation lock while running a
    /// statement that starts with <paramref name="statementStart"/>.
    /// </summary>
    /// <param name="statementStart">The beginning of the statement's text.</param>
    /// <param name="timeout">Maximum wait duration before failing.</param>
    /// <returns>A task that completes once a backend waits on a lock.</returns>
    /// <exception cref="TimeoutException">No backend waited on a lock within <paramref name="timeout"/>.</exception>
    public Task WaitForLockWaitAsync(string statementStart, TimeSpan timeout) =>
        WaitUntilActivityAsync(
            "wait_event_type = 'Lock'",
            statementStart,
            timeout,
            TimeSpan.FromMilliseconds(25),
            "waited on a lock for"
        );

    private async Task WaitUntilActivityAsync(
        string predicate,
        string statementStart,
        TimeSpan timeout,
        TimeSpan interval,
        string failureVerb
    )
    {
        var deadline = Stopwatch.StartNew();

        while (!await HasActivityAsync(predicate, statementStart))
        {
            if (deadline.Elapsed > timeout)
            {
                throw new TimeoutException(
                    $"No backend {failureVerb} '{statementStart}' within {timeout.TotalSeconds:0.#} s."
                );
            }

            await Task.Delay(interval);
        }
    }

    private async Task<bool> HasActivityAsync(string predicate, string statementStart)
    {
        await using var command = _dataSource.CreateCommand(
            $"SELECT count(*) FROM pg_stat_activity WHERE application_name = $1 AND {predicate} AND starts_with(query, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _applicationName });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = statementStart });

        return (long)(await command.ExecuteScalarAsync())! > 0;
    }
}
