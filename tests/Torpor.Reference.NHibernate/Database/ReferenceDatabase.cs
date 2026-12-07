using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Parcels;
using Torpor.NHibernateReference.Shipments;
using TUnit.Core.Interfaces;

namespace Torpor.NHibernateReference.Database;

/// <summary>
/// A throwaway PostgreSQL container (Docker), one per test session, with the parcel tables, the
/// NHibernate session factory under observation, and a connection of its own to read what is
/// committed, outside any NHibernate session.
/// </summary>
public sealed class ReferenceDatabase : IAsyncInitializer, IAsyncDisposable
{
    /// <summary>
    /// The image. A copy of <c>PostgresContainer.Image</c> (tests/Torpor.Npgsql.IntegrationTests),
    /// which ci.yml mirrors: this project references no Torpor test project, so keep the three in step.
    /// </summary>
    public const string Image = "postgres:17-alpine";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();
    private NpgsqlDataSource? _dataSource;
    private ISessionFactory? _sessions;
    private ISessionFactory? _shipmentSessions;

    /// <summary>Gets the NHibernate session factory, once initialized.</summary>
    public ISessionFactory Sessions =>
        _sessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets the NHibernate session factory of the shipments and carriers, once initialized.</summary>
    public ISessionFactory ShipmentSessions =>
        _shipmentSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    private NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var connectionString = _container.GetConnectionString();

        _dataSource = NpgsqlDataSource.Create(connectionString);

        await using var command = _dataSource.CreateCommand(ParcelMapping.Ddl);

        await command.ExecuteNonQueryAsync();

        _sessions = ParcelMapping.BuildSessionFactory(connectionString);

        ShipmentMapping.ExportSchema(connectionString);
        _shipmentSessions = ShipmentMapping.BuildSessionFactory(connectionString);
    }

    /// <summary>Reads the column names NHibernate's schema export gave a table, in table order.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The column names.</returns>
    public async Task<string[]> ColumnsOfAsync(string table)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_name = $1 ORDER BY ordinal_position"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = table });

        var columns = new List<string>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        return [.. columns];
    }

    /// <summary>Inserts and commits a shipment row outside NHibernate, with the foreign key as given.</summary>
    /// <param name="id">The identifier of the shipment.</param>
    /// <param name="carrierId">The foreign key, which may name no carrier.</param>
    /// <param name="carrierColumn">The column NHibernate gave the foreign key.</param>
    /// <returns>A task that completes when the row is committed.</returns>
    public async Task SeedShipmentAsync(Guid id, Guid carrierId, string carrierColumn)
    {
        await using var command = DataSource.CreateCommand(
            $"INSERT INTO {ShipmentMapping.ShipmentTable} (id, \"{carrierColumn}\") VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = carrierId });

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Tells whether a committed row of a table has an identifier, outside any NHibernate session.</summary>
    /// <param name="table">The table.</param>
    /// <param name="id">The identifier.</param>
    /// <returns><see langword="true"/> when the row exists.</returns>
    public async Task<bool> RowExistsAsync(string table, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (long)(await command.ExecuteScalarAsync() ?? 0L) > 0;
    }

    /// <summary>Inserts and commits a carrier outside NHibernate, so a session can load it.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="name">The name.</param>
    /// <returns>A task that completes when the row is committed.</returns>
    public async Task SeedCarrierAsync(Guid id, string name)
    {
        await using var command = DataSource.CreateCommand(
            $"INSERT INTO {ShipmentMapping.CarrierTable} (id, name) VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Inserts and commits a parcel outside NHibernate, so a session can load it.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="label">The label.</param>
    /// <returns>A task that completes when the row is committed.</returns>
    public async Task SeedAsync(Guid id, string label)
    {
        await using var command = DataSource.CreateCommand(
            $"INSERT INTO {ParcelMapping.Table} (id, label) VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = label });

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Reads the committed label of a parcel, outside any NHibernate session.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The label, or <see langword="null"/> when no committed row has that identifier.</returns>
    public async Task<string?> CommittedLabelAsync(Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT label FROM {ParcelMapping.Table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync() as string;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            _sessions?.Dispose();
            _shipmentSessions?.Dispose();

            if (_dataSource is not null)
            {
                await _dataSource.DisposeAsync();
            }
        }
        finally
        {
            await _container.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
