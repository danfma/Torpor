using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Audits;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Parcels;
using Torpor.NHibernateReference.Shipments;
using Torpor.NHibernateReference.Stateless;
using Torpor.NHibernateReference.Versions;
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
    /// The digest-pinned PostgreSQL image for reproducibility, kept in step with
    /// <c>scripts/test-npgsql-aot.sh</c> and <c>PostgresContainer.Image</c>
    /// (<c>scripts/check-postgres-image.sh</c>).
    /// </summary>
    public const string Image =
        "postgres:18-alpine@sha256:8b91ad9fee480dd9c050dd82285299bd6922db2a7cf19afb00fdb936ec561ce5";

    /// <summary>The <c>adonet.batch_size</c> of <see cref="BatchingStatelessSessions"/>.</summary>
    public const int StatelessBatchSize = 5;

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();
    private NpgsqlDataSource? _dataSource;
    private ISessionFactory? _sessions;
    private ISessionFactory? _shipmentSessions;
    private ISessionFactory? _ledgerSessions;
    private ISessionFactory? _auditSessions;
    private ISessionFactory? _statelessSessions;
    private ISessionFactory? _batchingStatelessSessions;
    private string? _connectionString;

    private readonly ConcurrentDictionary<string, Lazy<ISessionFactory>> _basketSessions = new();

    /// <summary>Gets the NHibernate session factory, once initialized.</summary>
    public ISessionFactory Sessions =>
        _sessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets the NHibernate session factory of the shipments and carriers, once initialized.</summary>
    public ISessionFactory LedgerSessions =>
        _ledgerSessions ?? throw new InvalidOperationException("The database is not initialized.");

    public ISessionFactory ShipmentSessions =>
        _shipmentSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets the NHibernate session factory of the immutable audit records, once initialized.</summary>
    public ISessionFactory AuditSessions =>
        _auditSessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets the NHibernate session factory of the stateless-session observations, once initialized.</summary>
    public ISessionFactory StatelessSessions =>
        _statelessSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>
    /// Gets the NHibernate session factory of the stateless-session observations with
    /// <c>adonet.batch_size</c> set to <see cref="StatelessBatchSize"/>, once initialized.
    /// </summary>
    public ISessionFactory BatchingStatelessSessions =>
        _batchingStatelessSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>
    /// Gets the session factory of one basket mapping variant, creating its tables on first use. A
    /// variant owns its two tables, so variants run in parallel.
    /// </summary>
    /// <param name="variant">The mapping variant.</param>
    /// <returns>The NHibernate session factory.</returns>
    public ISessionFactory BasketSessions(BasketVariant variant) =>
        _basketSessions
            .GetOrAdd(variant.Name, _ => new Lazy<ISessionFactory>(() =>
            {
                var connectionString = _connectionString
                    ?? throw new InvalidOperationException("The database is not initialized.");

                BasketMapping.ExportSchema(connectionString, variant);

                return BasketMapping.BuildSessionFactory(connectionString, variant);
            }))
            .Value;

    private NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var connectionString = _container.GetConnectionString();

        _connectionString = connectionString;

        _dataSource = NpgsqlDataSource.Create(connectionString);

        await using var command = _dataSource.CreateCommand(ParcelMapping.Ddl);

        await command.ExecuteNonQueryAsync();

        _sessions = ParcelMapping.BuildSessionFactory(connectionString);

        ShipmentMapping.ExportSchema(connectionString);
        _shipmentSessions = ShipmentMapping.BuildSessionFactory(connectionString);

        LedgerMapping.ExportSchema(connectionString);
        _ledgerSessions = LedgerMapping.BuildSessionFactory(connectionString);

        AuditMapping.ExportSchema(connectionString);
        _auditSessions = AuditMapping.BuildSessionFactory(connectionString);

        StatelessMapping.ExportSchema(connectionString);
        _statelessSessions = StatelessMapping.BuildSessionFactory(connectionString);
        _batchingStatelessSessions = StatelessMapping.BuildSessionFactory(
            connectionString,
            StatelessBatchSize
        );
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

    /// <summary>Runs a statement outside NHibernate; its parameters are <c>$1</c>, <c>$2</c>... in order.</summary>
    /// <param name="sql">The statement.</param>
    /// <param name="values">The parameter values.</param>
    /// <returns>A task that completes when the statement is committed.</returns>
    public async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var command = DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Reads a committed guid column of a row, outside any NHibernate session.</summary>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="id">The identifier of the row.</param>
    /// <returns>The value, or <see langword="null"/> for a missing row or a NULL.</returns>
    public async Task<int> IntColumnAsync(string table, string column, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT \"{column}\" FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (int)(await command.ExecuteScalarAsync() ?? -1);
    }

    /// <summary>Reads a committed text column of a row, outside any NHibernate session.</summary>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="id">The identifier of the row.</param>
    /// <returns>The value, or <see langword="null"/> for a missing row or a NULL.</returns>
    public async Task<string?> TextColumnAsync(string table, string column, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT \"{column}\" FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync() as string;
    }

    public async Task<Guid?> GuidColumnAsync(string table, string column, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT \"{column}\" FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync() as Guid?;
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
            _ledgerSessions?.Dispose();
            _auditSessions?.Dispose();
            _statelessSessions?.Dispose();
            _batchingStatelessSessions?.Dispose();

            foreach (var basketSessions in _basketSessions.Values)
            {
                if (basketSessions.IsValueCreated)
                {
                    basketSessions.Value.Dispose();
                }
            }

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
