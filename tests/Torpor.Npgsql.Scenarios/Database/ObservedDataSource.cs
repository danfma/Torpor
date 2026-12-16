using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// Owns a scenario's dedicated <see cref="NpgsqlDataSource"/> stamped with a unique
/// <c>application_name</c> and exposes its <see cref="ServerBackends"/> handle.
/// </summary>
internal sealed class ObservedDataSource : IAsyncDisposable
{
    private ObservedDataSource(NpgsqlDataSource dataSource, ServerBackends backends)
    {
        DataSource = dataSource;
        Backends = backends;
    }

    /// <summary>Gets the owned data source.</summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>Gets the server backends belonging to this data source.</summary>
    public ServerBackends Backends { get; }

    public ValueTask DisposeAsync() => DataSource.DisposeAsync();

    /// <summary>Opens a dedicated data source and its <see cref="ServerBackends"/> observer.</summary>
    /// <param name="database">The database.</param>
    /// <param name="prefix">Prefix for the unique <c>application_name</c>.</param>
    /// <param name="lockTimeout">
    /// Optional server-side <c>lock_timeout</c> appended via <c>Options</c>.
    /// </param>
    /// <param name="role">Optional PostgreSQL login role overriding the database user.</param>
    /// <param name="loggerFactory">Optional logger factory attached to the Npgsql builder.</param>
    /// <returns>The observed data source.</returns>
    public static ObservedDataSource Open(
        ScenarioDatabase database,
        string prefix,
        TimeSpan? lockTimeout = null,
        LoginRole? role = null,
        ILoggerFactory? loggerFactory = null
    )
    {
        var applicationName = $"{prefix}-{Guid.NewGuid():N}";
        var connectionString = ConnectionString(database, lockTimeout, applicationName, role);

        // The slim builder is the AOT-safe setup NpgsqlProvider documents.
        var builder = new NpgsqlSlimDataSourceBuilder(connectionString).EnableArrays();

        if (loggerFactory is not null)
        {
            builder.UseLoggerFactory(loggerFactory);
        }

        return new ObservedDataSource(
            builder.Build(),
            new ServerBackends(database.DataSource, applicationName)
        );
    }

    private static string ConnectionString(
        ScenarioDatabase database,
        TimeSpan? lockTimeout,
        string applicationName,
        LoginRole? role
    )
    {
        var builder = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            ApplicationName = applicationName,
        };

        if (role is not null)
        {
            builder.Username = role.Name;
            builder.Password = role.Password;
        }

        var connectionString = builder.ConnectionString;

        return lockTimeout is { } timeout
            ? WithLockTimeout(connectionString, timeout)
            : connectionString;
    }

    /// <summary>
    /// Appends <c>lock_timeout</c> to the connection's <c>Options</c>, keeping any it had. Below
    /// 1 ms it would round to 0, which disables the timeout, so it is rejected.
    /// </summary>
    internal static string WithLockTimeout(string connectionString, TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.FromMilliseconds(1));

        var setting = $"-c lock_timeout={(long)timeout.TotalMilliseconds}";
        var existing = new NpgsqlConnectionStringBuilder(connectionString).Options;

        return new NpgsqlConnectionStringBuilder(connectionString)
        {
            Options = string.IsNullOrWhiteSpace(existing) ? setting : $"{existing} {setting}",
        }.ConnectionString;
    }
}
