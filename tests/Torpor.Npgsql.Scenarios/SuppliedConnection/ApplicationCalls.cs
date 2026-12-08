using System;
using System.Data.Common;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.SuppliedConnection;

/// <summary>What the application does itself, with plain Npgsql, in each scenario, sync or async.</summary>
internal static class ApplicationCalls
{
    public static async Task<NpgsqlTransaction> BeginAsApplication(
        this NpgsqlConnection connection,
        SessionApi api
    ) =>
        api == SessionApi.Sync
            ? connection.BeginTransaction()
            : await connection.BeginTransactionAsync();

    public static async Task CommitAsApplication(this DbTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Commit();

            return;
        }

        await transaction.CommitAsync();
    }

    public static async Task RollbackAsApplication(this DbTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Rollback();

            return;
        }

        await transaction.RollbackAsync();
    }

    /// <summary>The first statement of the tenant's transaction, as the pilot sends it.</summary>
    public static Task SetTenantAsApplication(
        this NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenant,
        SessionApi api
    ) =>
        Execute(
            connection,
            transaction,
            "SELECT set_config('app.tenant_id', $1, true)",
            tenant.ToString(),
            api
        );

    public static Task InsertOutboxAsApplication(
        this NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        SessionApi api
    ) =>
        Execute(
            connection,
            transaction,
            "INSERT INTO finance.outbox (id, topic) VALUES ($1, 'ledger-changed')",
            id,
            api
        );

    /// <summary>Counts, as the application, how many of the two rows this transaction sees: a ledger entry and an outbox row.</summary>
    public static async Task<long> CountVisibleAsApplication(
        this NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid entry,
        Guid outbox,
        SessionApi api
    )
    {
        await using var command = new NpgsqlCommand(
            "SELECT (SELECT count(*) FROM finance.ledger_entries WHERE id = $1) + (SELECT count(*) FROM finance.outbox WHERE id = $2)",
            connection,
            transaction
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = entry });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = outbox });

        return (long)
            (
                api == SessionApi.Sync
                    ? command.ExecuteScalar()
                    : await command.ExecuteScalarAsync()
            )!;
    }

    private static async Task Execute<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        T value,
        SessionApi api
    )
        where T : notnull
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);

        command.Parameters.Add(new NpgsqlParameter<T> { TypedValue = value });

        if (api == SessionApi.Sync)
        {
            command.ExecuteNonQuery();

            return;
        }

        await command.ExecuteNonQueryAsync();
    }
}
