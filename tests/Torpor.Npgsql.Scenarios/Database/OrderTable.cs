using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>Seeds, changes and reads <c>orders</c> rows with plain Npgsql, outside the session under test.</summary>
internal sealed class OrderTable
{
    private readonly NpgsqlDataSource _dataSource;

    public OrderTable(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task InsertAsync(Guid id, string status, string? notes)
    {
        await using var command = _dataSource.CreateCommand(
            "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) "
                + "VALUES ($1, '2026-0042', $2, $3, NULL, 0, 99.9, 'BRL')"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = status });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = notes });

        await command.ExecuteNonQueryAsync();
    }

    public async Task SetTotalAmountAsync(Guid id, decimal amount)
    {
        await using var command = _dataSource.CreateCommand(
            "UPDATE orders SET total_amount = $1 WHERE id = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<decimal> { TypedValue = amount });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await command.ExecuteNonQueryAsync();
    }

    public async Task DeleteAsync(Guid id)
    {
        await using var command = _dataSource.CreateCommand("DELETE FROM orders WHERE id = $1");

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await command.ExecuteNonQueryAsync();
    }

    public async Task<OrderRow?> FindAsync(Guid id)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT id, number, status, notes, placed_at, version, total_amount, total_currency FROM orders WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new OrderRow(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetInt32(5),
            reader.GetDecimal(6),
            reader.GetString(7)
        );
    }

    /// <summary>
    /// Locks a row in a transaction of its own until the returned lock is disposed, so a session
    /// writing that row blocks.
    /// </summary>
    public async Task<IAsyncDisposable> LockAsync(Guid id)
    {
        var connection = await _dataSource.OpenConnectionAsync();

        try
        {
            var transaction = await connection.BeginTransactionAsync();

            try
            {
                await LockRowAsync(connection, transaction, id);

                return new RowLock(connection, transaction);
            }
            catch
            {
                await transaction.DisposeAsync();

                throw;
            }
        }
        catch
        {
            await connection.DisposeAsync();

            throw;
        }
    }

    private static async Task LockRowAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id
    )
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM orders WHERE id = $1 FOR UPDATE",
            connection,
            transaction
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        await command.ExecuteNonQueryAsync();
    }

    private sealed class RowLock(NpgsqlConnection connection, NpgsqlTransaction transaction)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await transaction.RollbackAsync();
            }
            finally
            {
                try
                {
                    await transaction.DisposeAsync();
                }
                finally
                {
                    await connection.DisposeAsync();
                }
            }
        }
    }
}
