using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// A lock held by a transaction of its own, outside the session under test, until disposed:
/// disposing it rolls the transaction back and releases its connection.
/// </summary>
internal sealed class HeldLock(NpgsqlConnection connection, NpgsqlTransaction transaction)
    : IAsyncDisposable
{
    /// <summary>Opens a connection, begins a transaction and takes the lock in it.</summary>
    /// <param name="dataSource">The data source outside the session under test.</param>
    /// <param name="take">Takes the lock on the connection, in the transaction.</param>
    /// <returns>The held lock.</returns>
    public static async Task<IAsyncDisposable> AcquireAsync(
        NpgsqlDataSource dataSource,
        Func<NpgsqlConnection, NpgsqlTransaction, Task> take
    )
    {
        var connection = await dataSource.OpenConnectionAsync();

        try
        {
            var transaction = await connection.BeginTransactionAsync();

            try
            {
                await take(connection, transaction);

                return new HeldLock(connection, transaction);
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
