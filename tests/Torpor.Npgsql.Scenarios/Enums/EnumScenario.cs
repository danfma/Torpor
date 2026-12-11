using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Appointments;

namespace Torpor.Npgsql.Scenarios.Enums;

/// <summary>
/// A session factory over the appointment mappings and a data source of its own, opened after the
/// enum schema exists so that Npgsql knows the native type.
/// </summary>
internal sealed class EnumScenario : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    private EnumScenario(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
        Factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            AppointmentMappings.AddTo
        );
    }

    public SessionFactory Factory { get; }

    public ISession OpenSession() => Factory.OpenSession();

    public static EnumScenario Open(ScenarioDatabase database) =>
        new(new NpgsqlSlimDataSourceBuilder(database.ConnectionString).Build());

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
}
