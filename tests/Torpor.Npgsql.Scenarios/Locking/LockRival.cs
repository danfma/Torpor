using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.Scenarios.Locking;

/// <summary>
/// The other transactions of a lock scenario: statements sent outside the session under test, on
/// connections whose <c>lock_timeout</c> is short. A statement that would wait for a lock the
/// session holds fails with <see cref="LockNotAvailable"/> instead of waiting, and one that does
/// not wait succeeds at once, so a scenario needs no sleep to tell the two apart.
/// </summary>
internal sealed class LockRival : IAsyncDisposable
{
    /// <summary>PostgreSQL's <c>lock_not_available</c>: a <c>NOWAIT</c> lock, or a wait longer than <c>lock_timeout</c>.</summary>
    public const string LockNotAvailable = "55P03";

    /// <summary>How long a statement of the rival, or of a session opened impatient, waits for a lock before it fails.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(300);

    private readonly NpgsqlDataSource _dataSource;

    private LockRival(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    /// <summary>Updates the holder of an account, a column of no unique index, in a transaction of its own.</summary>
    /// <returns>The rows updated.</returns>
    public Task<int> RenameAsync(Guid account, string holder) =>
        ExecuteAsync(
            "UPDATE lock_accounts SET holder = $2 WHERE id = $1",
            new NpgsqlParameter<Guid> { TypedValue = account },
            new NpgsqlParameter<string> { TypedValue = holder }
        );

    /// <summary>Inserts a movement that references an account, in a transaction of its own.</summary>
    /// <returns>The rows inserted.</returns>
    public Task<int> InsertMovementAsync(Guid account) =>
        ExecuteAsync(
            "INSERT INTO lock_movements (id, account_id, memo) VALUES ($1, $2, 'rival')",
            new NpgsqlParameter<Guid> { TypedValue = Guid.NewGuid() },
            new NpgsqlParameter<Guid> { TypedValue = account }
        );

    /// <summary>Inserts a movement that references an account and keeps its transaction open until disposed.</summary>
    /// <returns>The open transaction; disposing it rolls it back.</returns>
    public Task<IAsyncDisposable> HoldMovementAsync(Guid account) =>
        HeldLock.AcquireAsync(_dataSource, async (connection, transaction) =>
        {
            await using var command = new NpgsqlCommand(
                "INSERT INTO lock_movements (id, account_id, memo) VALUES ($1, $2, 'held')",
                connection,
                transaction
            );

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = Guid.NewGuid() });
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = account });

            await command.ExecuteNonQueryAsync();
        });

    /// <summary>Locks the row of an account with <c>FOR UPDATE</c> and keeps its transaction open until disposed.</summary>
    /// <returns>The open transaction; disposing it rolls it back.</returns>
    public Task<IAsyncDisposable> HoldAccountAsync(Guid account) =>
        HeldLock.AcquireAsync(_dataSource, async (connection, transaction) =>
        {
            await using var command = new NpgsqlCommand(
                "SELECT id FROM lock_accounts WHERE id = $1 FOR UPDATE",
                connection,
                transaction
            );

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = account });

            await command.ExecuteScalarAsync();
        });

    private async Task<int> ExecuteAsync(string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = _dataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>Opens the rival of one scenario, over connections of its own.</summary>
    /// <param name="database">The database.</param>
    /// <returns>The rival.</returns>
    public static LockRival Open(ScenarioDatabase database) => new(Impatient(database, Patience));

    /// <summary>A data source whose connections wait at most <paramref name="patience"/> for a lock.</summary>
    /// <param name="database">The database.</param>
    /// <param name="patience">The <c>lock_timeout</c> of every connection.</param>
    /// <returns>The data source, built as <c>NpgsqlProvider</c> documents for Native AOT.</returns>
    public static NpgsqlDataSource Impatient(ScenarioDatabase database, TimeSpan patience) =>
        new NpgsqlSlimDataSourceBuilder(
            NpgsqlScenario.WithLockTimeout(database.ConnectionString, patience)
        ).Build();
}
