using System;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// The one PostgreSQL database every library reads and writes: the Ordering <c>orders</c> table,
/// created from <see cref="OrderingSchema"/> and filled with <see cref="SeedOrders.Count"/> rows.
/// </summary>
public static class BenchmarkDatabase
{
    /// <summary>The variable holding the connection string; scripts/run-benchmarks.sh sets it.</summary>
    public const string ConnectionStringVariable = "TORPOR_BENCH_PG";

    /// <summary>Reads the connection string; BenchmarkDotNet's child processes inherit it.</summary>
    /// <exception cref="InvalidOperationException">The variable is unset or blank.</exception>
    public static string ConnectionString =>
        Environment.GetEnvironmentVariable(ConnectionStringVariable) is { } value
        && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException(
                $"Set {ConnectionStringVariable} to a PostgreSQL connection string, or run scripts/run-benchmarks.sh."
            );

    /// <summary>
    /// Creates the table and replaces its rows with the seed, once per benchmark run. It first removes
    /// any <see cref="UpdateAudit"/> trigger a killed run left behind.
    /// </summary>
    public static async Task PrepareAsync(string connectionString)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        await using (var schema = dataSource.CreateCommand(OrderingSchema.ReadPostgreSql()))
        {
            await schema.ExecuteNonQueryAsync();
        }

        await UpdateAudit.RemoveAsync(dataSource);

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var truncate = new NpgsqlCommand("TRUNCATE orders", connection, transaction))
        {
            await truncate.ExecuteNonQueryAsync();
        }

        await SeedOrders.InsertAsync(connection);
        await transaction.CommitAsync();

        await using var analyze = dataSource.CreateCommand("VACUUM ANALYZE orders");

        await analyze.ExecuteNonQueryAsync();
    }
}
