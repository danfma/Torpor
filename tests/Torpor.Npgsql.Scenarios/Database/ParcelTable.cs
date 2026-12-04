using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>Locks the <c>parcels</c> table with plain Npgsql, outside the session under test.</summary>
internal sealed class ParcelTable
{
    private readonly NpgsqlDataSource _dataSource;

    public ParcelTable(NpgsqlDataSource dataSource) => _dataSource = dataSource;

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
