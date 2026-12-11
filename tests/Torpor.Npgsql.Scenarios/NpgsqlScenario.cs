using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Npgsql.Scenarios;

/// <summary>
/// One scenario's session factory over a data source of its own, with the statements and parameters
/// that data source sent, plus plain access to the rows for verification.
/// </summary>
internal sealed class NpgsqlScenario : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly CommandLog _log;

    private NpgsqlScenario(
        ScenarioDatabase database,
        NpgsqlDataSource dataSource,
        CommandLog log,
        WriteBatching? batching,
        string applicationName,
        SessionDiagnostics? diagnostics
    )
    {
        _dataSource = dataSource;
        _log = log;
        Orders = new OrderTable(database.DataSource);
        Parcels = new ParcelTable(database.DataSource);
        Topics = new TopicTable(database.DataSource);
        Albums = new AlbumTables(database.DataSource);
        Backends = new ServerBackends(database.DataSource, applicationName);

        var provider = NpgsqlProvider.Create(dataSource);

        Factory = SessionFactory.Create(
            provider with
            {
                Binder = Binder,
                WriteBatching = batching ?? provider.WriteBatching,
            },
            ScenarioMappings.AddTo,
            TenantIsolation.None,
            diagnostics ?? SessionDiagnostics.None
        );
    }

    /// <summary>Gets the factory under test.</summary>
    public SessionFactory Factory { get; }

    /// <summary>Gets the parameters the factory's sessions bound.</summary>
    public RecordingNpgsqlBinder Binder { get; } = new();

    /// <summary>Gets the statements the factory's sessions sent, one per line.</summary>
    public string Statements => _log.Statements;

    /// <summary>Gets plain access to the <c>orders</c> table.</summary>
    public OrderTable Orders { get; }

    /// <summary>Gets plain access to the <c>parcels</c> table.</summary>
    public ParcelTable Parcels { get; }

    /// <summary>Gets plain access to the <c>topics</c> table.</summary>
    public TopicTable Topics { get; }

    /// <summary>Gets plain access to the album tables.</summary>
    public AlbumTables Albums { get; }

    /// <summary>Gets the server processes behind the factory's connections.</summary>
    public ServerBackends Backends { get; }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    /// <summary>Opens a scenario over its own data source.</summary>
    /// <param name="database">The database.</param>
    /// <param name="batching">
    /// Overrides the provider's batching; by default, what NpgsqlProvider sets.
    /// </param>
    /// <param name="lockTimeout">
    /// The server's <c>lock_timeout</c> for the scenario's connections: a statement that waits
    /// longer for a lock fails with 55P03. By default, PostgreSQL's (no timeout).
    /// </param>
    /// <param name="role">
    /// The role the scenario's connections log in as; by default, the database's user.
    /// </param>
    /// <param name="diagnostics">
    /// How the factory's sessions report their statements (ADR-0028); by default, not at all.
    /// </param>
    /// <returns>The scenario.</returns>
    public static NpgsqlScenario Open(
        ScenarioDatabase database,
        WriteBatching? batching = null,
        TimeSpan? lockTimeout = null,
        LoginRole? role = null,
        SessionDiagnostics? diagnostics = null
    )
    {
        var log = new CommandLog();
        var applicationName = $"torpor-scenario-{Guid.NewGuid():N}";
        var connectionString = ConnectionString(database, lockTimeout, applicationName, role);

        // The slim builder is the AOT-safe setup NpgsqlProvider documents.
        var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString)
            .UseLoggerFactory(log)
            .EnableArrays()
            .Build();

        return new NpgsqlScenario(
            database,
            dataSource,
            log,
            batching,
            applicationName,
            diagnostics
        );
    }

    /// <summary>
    /// The database's connection string with the scenario's own <c>application_name</c>, which
    /// finds its backends on the server, its role and its <c>lock_timeout</c>, if any.
    /// </summary>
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
