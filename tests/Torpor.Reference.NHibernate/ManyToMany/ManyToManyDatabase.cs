using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Database;
using TUnit.Core.Interfaces;

namespace Torpor.NHibernateReference.ManyToMany;

/// <summary>
/// A self-contained PostgreSQL container and NHibernate session factories for the ADR-0035
/// many-to-many reference probes.
/// </summary>
public sealed class ManyToManyDatabase : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        ReferenceDatabase.Image
    ).Build();

    private NpgsqlDataSource? _dataSource;
    private ISessionFactory? _defaultSessions;
    private ISessionFactory? _noOptLockSessions;
    private ISessionFactory? _primaryKeySessions;

    /// <summary>Default owning bag (OptimisticLock=true, Cascade=Persist, no PK on join table).</summary>
    public ISessionFactory DefaultSessions =>
        _defaultSessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Variant with OptimisticLock=false on the owning bag.</summary>
    public ISessionFactory NoOptLockSessions =>
        _noOptLockSessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Variant whose join table has an explicit composite PRIMARY KEY.</summary>
    public ISessionFactory PrimaryKeySessions =>
        _primaryKeySessions
        ?? throw new InvalidOperationException("The database is not initialized.");

    private NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var connectionString = _container.GetConnectionString();

        _dataSource = NpgsqlDataSource.Create(connectionString);

        CourseTagMapping.ExportSchema(connectionString, CourseTagVariant.Default);

        _defaultSessions = CourseTagMapping.BuildSessionFactory(
            connectionString,
            CourseTagVariant.Default
        );

        CourseTagMapping.ExportSchema(connectionString, CourseTagVariant.NoOptLock);

        _noOptLockSessions = CourseTagMapping.BuildSessionFactory(
            connectionString,
            CourseTagVariant.NoOptLock
        );

        CourseTagMapping.ExportSchema(connectionString, CourseTagVariant.PrimaryKeyed);

        await ExecuteAsync(
            $"ALTER TABLE {CourseTagVariant.PrimaryKeyed.JoinTable} ADD PRIMARY KEY (course_id, tag_id)"
        );

        _primaryKeySessions = CourseTagMapping.BuildSessionFactory(
            connectionString,
            CourseTagVariant.PrimaryKeyed
        );
    }

    public async Task ExecuteAsync(string sql, params object?[] values)
    {
        await using var command = DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        }

        await command.ExecuteNonQueryAsync();
    }

    public async Task<long> JoinRowCountAsync(string joinTable, Guid courseId)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT count(*) FROM {joinTable} WHERE course_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = courseId });

        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    public async Task<List<(Guid CourseId, Guid TagId)>> JoinRowsAsync(
        string joinTable,
        Guid courseId
    )
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT course_id, tag_id FROM {joinTable} WHERE course_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = courseId });

        var rows = new List<(Guid, Guid)>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetGuid(0), reader.GetGuid(1)));
        }

        return rows;
    }

    public async Task<int> IntColumnAsync(string table, string column, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT \"{column}\" FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (int)(await command.ExecuteScalarAsync() ?? -1);
    }

    public async Task<bool> RowExistsAsync(string table, Guid id)
    {
        await using var command = DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (long)(await command.ExecuteScalarAsync() ?? 0L) > 0;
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
            _primaryKeySessions?.Dispose();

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
