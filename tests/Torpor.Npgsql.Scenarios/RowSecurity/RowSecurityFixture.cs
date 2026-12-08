using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowSecurity;

namespace Torpor.Npgsql.Scenarios.RowSecurity;

/// <summary>
/// What the row-level security scenarios share: a restricted role, a data source that connects as
/// it, the session factory over <c>finance.ledger_entries</c>, and seeding and reading as the
/// database's superuser.
/// </summary>
internal sealed class RowSecurityFixture(ScenarioDatabase database)
{
    /// <summary>Granting on one table from two tests at once fails with "tuple concurrently updated".</summary>
    public const string Grants = "row-security-grants";

    public static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
            catalog.Add<LedgerEntryPersistence, LedgerEntry, Guid, LedgerEntrySnapshot>()
        );

    /// <summary>
    /// A role that does not own the table, is no superuser and cannot bypass row-level security,
    /// checked in the catalog so the scenario cannot pass for the wrong reason.
    /// </summary>
    public async Task<LoginRole> RestrictedRoleAsync()
    {
        var role = await LoginRole.CreateAsync(database.DataSource, static name =>
            $"GRANT USAGE ON SCHEMA finance TO {name}; "
            + $"GRANT SELECT, INSERT, UPDATE, DELETE ON finance.ledger_entries TO {name}; "
            + $"GRANT SELECT, INSERT ON finance.outbox TO {name}"
        );

        await using var command = database.DataSource.CreateCommand(
            """
            SELECT NOT r.rolsuper AND NOT r.rolbypassrls AND c.relowner <> r.oid
                AND c.relrowsecurity AND c.relforcerowsecurity
            FROM pg_roles r, pg_class c
            WHERE r.rolname = $1 AND c.oid = 'finance.ledger_entries'::regclass
            """
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = role.Name });

        await Assert.That((bool)(await command.ExecuteScalarAsync())!).IsTrue();

        return role;
    }

    public NpgsqlDataSource DataSourceOf(LoginRole role)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            Username = role.Name,
            Password = role.Password,
        }.ConnectionString;

        return new NpgsqlSlimDataSourceBuilder(connectionString).Build();
    }

    /// <summary>Writes a row as the database's superuser, which row-level security never restricts.</summary>
    public async Task SeedAsync(Guid id, Guid tenant, string memo)
    {
        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO finance.ledger_entries (id, tenant_id, memo) VALUES ($1, $2, $3)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = memo });

        await command.ExecuteNonQueryAsync();
    }

    public async Task<string?> MemoAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT memo FROM finance.ledger_entries WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string?)await command.ExecuteScalarAsync();
    }
}
