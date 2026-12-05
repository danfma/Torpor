using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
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
        WriteBatching? batching
    )
    {
        _dataSource = dataSource;
        _log = log;
        Orders = new OrderTable(database.DataSource);
        Parcels = new ParcelTable(database.DataSource);
        Topics = new TopicTable(database.DataSource);

        var provider = NpgsqlProvider.Create(dataSource);

        Factory = SessionFactory.Create(
            provider with
            {
                Binder = Binder,
                WriteBatching = batching ?? provider.WriteBatching,
            },
            ScenarioMappings.AddTo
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
    /// <returns>The scenario.</returns>
    public static NpgsqlScenario Open(
        ScenarioDatabase database,
        WriteBatching? batching = null,
        TimeSpan? lockTimeout = null
    )
    {
        var log = new CommandLog();
        var connectionString = ConnectionString(database, lockTimeout);

        // The slim builder is the AOT-safe setup NpgsqlProvider documents.
        var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString)
            .UseLoggerFactory(log)
            .Build();

        return new NpgsqlScenario(database, dataSource, log, batching);
    }

    private static string ConnectionString(ScenarioDatabase database, TimeSpan? lockTimeout) =>
        lockTimeout is { } timeout
            ? WithLockTimeout(database.ConnectionString, timeout)
            : database.ConnectionString;

    /// <summary>
    /// Appends <c>lock_timeout</c> to the connection's <c>Options</c>, keeping any it had. Below
    /// 1 ms it would round to 0, which disables the timeout, so it is rejected.
    /// </summary>
    private static string WithLockTimeout(string connectionString, TimeSpan timeout)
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
