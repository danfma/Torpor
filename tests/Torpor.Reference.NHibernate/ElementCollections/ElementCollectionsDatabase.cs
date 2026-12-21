using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Database;
using TUnit.Core.Interfaces;

namespace Torpor.NHibernateReference.ElementCollections;

/// <summary>
/// A self-contained PostgreSQL container and NHibernate session factories for the ADR-0036
/// element-collection reference probes.
/// </summary>
public sealed class ElementCollectionsDatabase : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        ReferenceDatabase.Image
    ).Build();

    private NpgsqlDataSource? _dataSource;
    private ISessionFactory? _defaultSessions;
    private ISessionFactory? _noOptLockSessions;

    /// <summary>Default mapping with OptimisticLock=true.</summary>
    public ISessionFactory DefaultSessions =>
        _defaultSessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Variant with OptimisticLock=false.</summary>
    public ISessionFactory NoOptLockSessions =>
        _noOptLockSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    private NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var connectionString = _container.GetConnectionString();

        _dataSource = NpgsqlDataSource.Create(connectionString);

        WorkOrderMapping.ExportSchema(connectionString, WorkOrderVariant.Default);

        _defaultSessions = WorkOrderMapping.BuildSessionFactory(
            connectionString,
            WorkOrderVariant.Default
        );

        WorkOrderMapping.ExportSchema(connectionString, WorkOrderVariant.NoOptLock);

        _noOptLockSessions = WorkOrderMapping.BuildSessionFactory(
            connectionString,
            WorkOrderVariant.NoOptLock
        );
    }

    public async Task<List<string>> TagsAsync(string table, Guid orderId)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT tag FROM {table} WHERE work_order_id = $1 ORDER BY tag"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });

        var rows = new List<string>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    public async Task<List<int>> FlagsAsync(string table, Guid orderId)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT flag FROM {table} WHERE work_order_id = $1 ORDER BY flag"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });

        var rows = new List<int>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetInt32(0));
        }

        return rows;
    }

    public async Task<string?> AllocationNoteAsync(string table, Guid orderId, string accountCode)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT note FROM {table} WHERE work_order_id = $1 AND account_code = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = accountCode });

        return await command.ExecuteScalarAsync() as string;
    }

    public async Task<long> RowCountAsync(string table, Guid orderId)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE work_order_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });

        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    public async Task<int> IntColumnAsync(string table, string column, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT \"{column}\" FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (int)(await command.ExecuteScalarAsync() ?? -1);
    }

    public async Task<Dictionary<string, (string DataType, string IsNullable)>> ColumnsAsync(
        string table
    )
    {
        await using var command = DataSource.CreateCommand(
            """
            SELECT column_name, data_type, is_nullable
            FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = $1
            ORDER BY ordinal_position
            """
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = table });

        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            result[reader.GetString(0)] = (reader.GetString(1), reader.GetString(2));
        }

        return result;
    }

    public async Task<bool> HasPrimaryKeyAsync(string table)
    {
        await using var command = DataSource.CreateCommand(
            """
            SELECT count(*)
            FROM information_schema.table_constraints
            WHERE table_schema = current_schema()
              AND table_name = $1
              AND constraint_type = 'PRIMARY KEY'
            """
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = table });

        return (long)(await command.ExecuteScalarAsync() ?? 0L) > 0;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            _defaultSessions?.Dispose();
            _noOptLockSessions?.Dispose();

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
