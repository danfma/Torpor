using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios;

/// <summary>
/// One scenario's session factory over a data source of its own, with the statements and parameters
/// that data source sent, plus plain access to the rows for verification.
/// </summary>
internal sealed class NpgsqlScenario : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly CommandLog _log;

    private NpgsqlScenario(ScenarioDatabase database, NpgsqlDataSource dataSource, CommandLog log)
    {
        _dataSource = dataSource;
        _log = log;
        Orders = new OrderTable(database.DataSource);

        Factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource) with
            {
                Binder = Binder,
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

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    public static NpgsqlScenario Open(ScenarioDatabase database)
    {
        var log = new CommandLog();

        // The slim builder is the AOT-safe setup NpgsqlProvider documents.
        var dataSource = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
            .UseLoggerFactory(log)
            .Build();

        return new NpgsqlScenario(database, dataSource, log);
    }
}
