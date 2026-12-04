using System;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.NHibernateReference.Parcels;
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

    /// <summary>Gets the NHibernate session factory, once initialized.</summary>
    public ISessionFactory Sessions =>
        _sessions ?? throw new InvalidOperationException("The database is not initialized.");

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
