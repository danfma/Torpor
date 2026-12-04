using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// Counts the <c>UPDATE</c> statements PostgreSQL runs on <c>orders</c>, with a statement-level
/// trigger: it fires for every <c>UPDATE</c> any library sends, even one that matches no row, so it
/// is one ground truth for all of them. Installed only while the writes are verified, never while
/// they are measured.
/// </summary>
public sealed class UpdateAudit : IAsyncDisposable
{
    private const string Install = """
        CREATE TABLE IF NOT EXISTS orders_update_audit (updates bigint NOT NULL);
        TRUNCATE orders_update_audit;
        INSERT INTO orders_update_audit VALUES (0);
        CREATE OR REPLACE FUNCTION orders_count_update() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            UPDATE orders_update_audit SET updates = updates + 1;
            RETURN NULL;
        END $$;
        DROP TRIGGER IF EXISTS orders_update_audit ON orders;
        CREATE TRIGGER orders_update_audit AFTER UPDATE ON orders
            FOR EACH STATEMENT EXECUTE FUNCTION orders_count_update();
        """;

    private const string Uninstall = """
        DROP TRIGGER IF EXISTS orders_update_audit ON orders;
        DROP FUNCTION IF EXISTS orders_count_update();
        DROP TABLE IF EXISTS orders_update_audit;
        """;

    private readonly NpgsqlDataSource _dataSource;

    private UpdateAudit(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    /// <summary>Runs <paramref name="operation"/> and returns how many UPDATE statements it caused.</summary>
    public async Task<long> CountAsync(Func<Task> operation)
    {
        var before = await ReadAsync();

        await operation();

        return await ReadAsync() - before;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await RemoveAsync(_dataSource);
        }
        finally
        {
            await _dataSource.DisposeAsync();
        }
    }

    private async Task<long> ReadAsync()
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT updates FROM orders_update_audit"
        );

        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Installs the trigger with the count at zero.</summary>
    public static async Task<UpdateAudit> StartAsync(string connectionString)
    {
        var dataSource = NpgsqlDataSource.Create(connectionString);

        try
        {
            await using var command = dataSource.CreateCommand(Install);

            await command.ExecuteNonQueryAsync();

            return new UpdateAudit(dataSource);
        }
        catch
        {
            await dataSource.DisposeAsync();

            throw;
        }
    }

    /// <summary>
    /// Drops the trigger, its function and its table if they exist: on dispose, and before seeding,
    /// so a run killed during verification cannot leave the trigger on the measured table.
    /// </summary>
    public static async Task RemoveAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(Uninstall);

        await command.ExecuteNonQueryAsync();
    }
}
