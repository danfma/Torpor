using System;
using System.Threading;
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
    /// statement that starts with <paramref name="statementStart"/>, or fails early if
    /// <paramref name="blocked"/> completes before waiting.
    /// </summary>
    /// <param name="statementStart">The beginning of the statement's text.</param>
    /// <param name="blocked">The task expected to block on the lock.</param>
    /// <param name="timeout">Maximum wait duration before failing.</param>
    /// <returns>A task that completes once a backend waits on a lock.</returns>
    /// <exception cref="TimeoutException">No backend waited on a lock within <paramref name="timeout"/>.</exception>
    public Task WaitForLockWaitAsync(string statementStart, Task blocked, TimeSpan timeout) =>
        WaitUntilActivityAsync(
            "wait_event_type = 'Lock'",
            statementStart,
            timeout,
            TimeSpan.FromMilliseconds(25),
            "waited on a lock for",
            blocked
        );

    private async Task WaitUntilActivityAsync(
        string predicate,
        string statementStart,
        TimeSpan timeout,
        TimeSpan interval,
        string failureVerb,
        Task? blocked = null
    )
    {
        using var budget = new CancellationTokenSource(timeout);

        try
        {
            while (!await HasActivityAsync(predicate, statementStart, budget.Token))
            {
                await ThrowIfCompletedAsync(blocked, statementStart);

                if (blocked is not null)
                {
                    await Task.WhenAny(blocked, Task.Delay(interval, budget.Token));
                    await ThrowIfCompletedAsync(blocked, statementStart);
                }
                else
                {
                    await Task.Delay(interval, budget.Token);
                }

                budget.Token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            await ThrowIfCompletedAsync(blocked, statementStart);

            throw new TimeoutException(
                $"No backend {failureVerb} '{statementStart}' within {timeout.TotalSeconds:0.#} s."
            );
        }
    }

    private static async Task ThrowIfCompletedAsync(Task? blocked, string statementStart)
    {
        if (blocked is not { IsCompleted: true })
        {
            return;
        }

        await blocked;

        throw new InvalidOperationException(
            $"The blocked operation completed without waiting on a lock for '{statementStart}'."
        );
    }

    private async Task<bool> HasActivityAsync(
        string predicate,
        string statementStart,
        CancellationToken cancellationToken
    )
    {
        await using var command = _dataSource.CreateCommand(
            $"SELECT count(*) FROM pg_stat_activity WHERE application_name = $1 AND {predicate} AND starts_with(query, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _applicationName });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = statementStart });

        return (long)(await command.ExecuteScalarAsync(cancellationToken))! > 0;
    }
}
