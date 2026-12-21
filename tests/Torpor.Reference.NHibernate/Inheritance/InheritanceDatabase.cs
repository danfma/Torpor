using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Database;
using TUnit.Core.Interfaces;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>
/// A self-contained PostgreSQL container and NHibernate session factories for the ADR-0034
/// table-per-hierarchy inheritance reference probes.
/// </summary>
public sealed class InheritanceDatabase : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        ReferenceDatabase.Image
    ).Build();

    private NpgsqlDataSource? _dataSource;
    private ISessionFactory? _sessions;
    private ISessionFactory? _forcedSessions;

    /// <summary>Gets the NHibernate session factory with default discriminator settings (<c>force=false</c>).</summary>
    public ISessionFactory Sessions =>
        _sessions ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets the NHibernate session factory with <c>force=true</c> on the discriminator.</summary>
    public ISessionFactory ForcedSessions =>
        _forcedSessions ?? throw new InvalidOperationException("The database is not initialized.");

    private NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var connectionString = _container.GetConnectionString();

        _dataSource = NpgsqlDataSource.Create(connectionString);

        PaymentMapping.ExportSchema(connectionString, PaymentVariant.Default);
        _sessions = PaymentMapping.BuildSessionFactory(connectionString, PaymentVariant.Default);

        PaymentMapping.ExportSchema(connectionString, PaymentVariant.Forced);

        _forcedSessions = PaymentMapping.BuildSessionFactory(
            connectionString,
            PaymentVariant.Forced
        );

        PaymentMapping.ExportSchema(connectionString, PaymentVariant.SubclassNotNull);
    }

    /// <summary>Executes SQL outside NHibernate using positional parameters <c>$1</c>, <c>$2</c>...</summary>
    public async Task ExecuteAsync(string sql, params object?[] values)
    {
        await using var command = DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Reads <c>information_schema.columns.is_nullable</c> for every column of a table.</summary>
    public async Task<Dictionary<string, string>> ColumnNullabilityAsync(string table)
    {
        await using var command = DataSource.CreateCommand(
            """
            SELECT column_name, is_nullable
            FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = $1
            ORDER BY ordinal_position
            """
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = table });

        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            result[reader.GetString(0)] = reader.GetString(1);
        }

        return result;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            _sessions?.Dispose();
            _forcedSessions?.Dispose();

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
