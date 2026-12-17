using System;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Persistence;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// The one PostgreSQL database every library reads and writes: the Ordering <c>orders</c> table,
/// created from <see cref="OrderingSchema"/> and filled with <see cref="SeedOrders.Count"/> rows, plus the
/// customers and lines of <see cref="SeedChildren"/>.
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
    /// Deletes the orders the insert benchmarks added (see <see cref="NewOrders"/>), so the table
    /// stays at the seed between iterations. Synchronous, for BenchmarkDotNet's cleanup hooks.
    /// </summary>
    public static void DeleteInsertedOrders(string connectionString)
    {
        using var dataSource = NpgsqlDataSource.Create(connectionString);
        using var command = dataSource.CreateCommand("DELETE FROM orders WHERE number = $1");

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = NewOrders.Number });
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Vacuums (and analyzes) <c>orders</c>, so rows a benchmark deleted or updated are not dead rows
    /// the next one reads past. Synchronous, for BenchmarkDotNet's cleanup hooks.
    /// </summary>
    public static void VacuumOrders(string connectionString)
    {
        using var dataSource = NpgsqlDataSource.Create(connectionString);
        using var command = dataSource.CreateCommand("VACUUM ANALYZE orders");

        command.ExecuteNonQuery();
    }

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

        await using (var tagSchema = dataSource.CreateCommand(SeedTags.Schema))
        {
            await tagSchema.ExecuteNonQueryAsync();
        }

        await UpdateAudit.RemoveAsync(dataSource);

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (
            var truncate = new NpgsqlCommand(
                "TRUNCATE order_lines, orders, customers, order_tags",
                connection,
                transaction
            )
        )
        {
            await truncate.ExecuteNonQueryAsync();
        }

        await SeedOrders.InsertAsync(connection);
        await SeedChildren.InsertAsync(connection);
        await SeedTags.InsertAsync(connection);
        await transaction.CommitAsync();

        foreach (var table in new[] { "orders", "order_lines", "customers", "order_tags" })
        {
            await using var analyze = dataSource.CreateCommand($"VACUUM ANALYZE {table}");

            await analyze.ExecuteNonQueryAsync();
        }
    }
}
