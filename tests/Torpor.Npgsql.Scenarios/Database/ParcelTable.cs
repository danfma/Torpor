using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>Seeds and locks the <c>parcels</c> table with plain Npgsql, outside the session under test.</summary>
internal sealed class ParcelTable
{
    /// <summary>
    /// The constraint key of every scenario that touches <c>parcels</c>: one of them locks the
    /// whole table in <c>ACCESS EXCLUSIVE</c> mode, so they never run in parallel.
    /// </summary>
    internal const string LockKey = "parcels";

    private readonly NpgsqlDataSource _dataSource;

    public ParcelTable(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task InsertAsync(Guid id, Guid? orderId)
    {
        await using var command = _dataSource.CreateCommand(
            "INSERT INTO parcels (id, order_id) VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)orderId ?? DBNull.Value });

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Locks the whole table in ACCESS EXCLUSIVE mode, in a transaction of its own, until the
    /// returned lock is disposed, so even a session reading a parcel blocks.
    /// </summary>
    public Task<IAsyncDisposable> LockAsync() => HeldLock.AcquireAsync(_dataSource, LockTableAsync);

    private static async Task LockTableAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    )
    {
        await using var command = new NpgsqlCommand(
            "LOCK TABLE parcels IN ACCESS EXCLUSIVE MODE",
            connection,
            transaction
        );

        await command.ExecuteNonQueryAsync();
    }
}
