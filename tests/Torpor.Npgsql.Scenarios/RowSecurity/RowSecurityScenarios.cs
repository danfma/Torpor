using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowSecurity;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.RowSecurity;

/// <summary>
/// Pins what an application that isolates tenants with PostgreSQL row-level security relies on, with
/// no Torpor tenancy involved: <c>tenant_id</c> is an ordinary mapped column, the table has
/// <c>ENABLE</c> and <c>FORCE ROW LEVEL SECURITY</c>, and the session connects as a role that is
/// neither the owner nor <c>BYPASSRLS</c>. The tenant reaches the policy through
/// <c>set_config('app.tenant_id', …, true)</c>, which lasts until the transaction ends.
/// </summary>
/// <remarks>
/// The current limit, pinned here too: outside an explicit Torpor transaction every statement is its
/// own transaction, so a transaction-local setting never reaches the next statement, and a session
/// sees no row.
/// </remarks>
public abstract class RowSecurityScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS finance;
        CREATE TABLE IF NOT EXISTS finance.ledger_entries (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL, memo text NOT NULL
        );
        ALTER TABLE finance.ledger_entries ENABLE ROW LEVEL SECURITY;
        ALTER TABLE finance.ledger_entries FORCE ROW LEVEL SECURITY;
        DROP POLICY IF EXISTS tenant_isolation ON finance.ledger_entries;
        CREATE POLICY tenant_isolation ON finance.ledger_entries
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
        """;

    /// <summary>Granting on one table from two tests at once fails with "tuple concurrently updated".</summary>
    private const string Grants = "row-security-grants";

    /// <summary>The policy's refusal: "new row violates row-level security policy".</summary>
    private const string InsufficientPrivilege = "42501";

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InATransactionThatSetsTheTenantFirstEveryOperationSeesOnlyThatTenant(
        SessionApi api
    )
    {
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var (own, foreign, added) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedAsync(own, mine, "own");
        await SeedAsync(foreign, theirs, "foreign");

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = DataSourceOf(role);
        var factory = Factory(dataSource);

        await using (var session = factory.OpenSession())
        {
            var transaction = await session.Begin(api);

            await SetTenantAsync(session, mine, api);

            // Get: the foreign row has that key, and the policy hides it.
            var entry = (await session.Get<LedgerEntry, Guid>(api, own))!;

            await Assert.That(entry.Memo).IsEqualTo("own");
            await Assert.That(await session.Get<LedgerEntry, Guid>(api, foreign)).IsNull();

            // Criteria: both keys are asked for, and only the tenant's row comes back.
            var both = session.Query<LedgerEntry>().Where(LedgerEntryColumns.Id.In(own, foreign));

            var listed = api == SessionApi.Async ? await both.ListAsync() : both.List();
            var counted = api == SessionApi.Async ? await both.CountAsync() : both.Count();

            await Assert.That(listed.Count).IsEqualTo(1);
            await Assert.That(ReferenceEquals(listed[0], entry)).IsTrue();
            await Assert.That(counted).IsEqualTo(1L);

            // Insert and update, then delete, all inside the tenant.
            var inserted = new LedgerEntry(added, mine, "added");

            session.Add(inserted);
            entry.Annotate("changed");
            await session.Flush(api);

            inserted.Annotate("added, then changed");
            session.Delete(entry);
            await transaction.Commit(api);
        }

        await Assert.That(await MemoAsync(own)).IsNull();
        await Assert.That(await MemoAsync(added)).IsEqualTo("added, then changed");
        await Assert.That(await MemoAsync(foreign)).IsEqualTo("foreign");
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertWithAnotherTenantsIdIsRejectedByThePolicy(SessionApi api)
    {
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var smuggled = Guid.NewGuid();

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = DataSourceOf(role);
        await using var session = Factory(dataSource).OpenSession();
        var transaction = await session.Begin(api);

        await SetTenantAsync(session, mine, api);
        session.Add(new LedgerEntry(smuggled, theirs, "smuggled"));

        var refusal = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refusal!.SqlState).IsEqualTo(InsufficientPrivilege);
        await Assert.That(refusal.MessageText).Contains("row-level security policy");

        await transaction.Rollback(api);

        await Assert.That(await MemoAsync(smuggled)).IsNull();
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OutsideAnExplicitTransactionTheSettingIsGoneAndTheSessionSeesNoRow(
        SessionApi api
    )
    {
        var mine = Guid.NewGuid();
        var own = Guid.NewGuid();

        await SeedAsync(own, mine, "own");

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = DataSourceOf(role);
        await using var session = Factory(dataSource).OpenSession();

        // Today's limit. In autocommit each statement is its own transaction, so the
        // transaction-local setting ends with the statement that made it.
        await SetTenantAsync(session, mine, api);

        await Assert.That(await session.Get<LedgerEntry, Guid>(api, own)).IsNull();

        var all = session.Query<LedgerEntry>().Where(LedgerEntryColumns.Id.Eq(own));

        await Assert
            .That(api == SessionApi.Async ? await all.CountAsync() : all.Count())
            .IsEqualTo(0L);

        // A write has no tenant either: the policy's WITH CHECK refuses the row.
        session.Add(new LedgerEntry(Guid.NewGuid(), mine, "no tenant in this transaction"));

        var refusal = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refusal!.SqlState).IsEqualTo(InsufficientPrivilege);

        // The row is there: the same session reads it once a transaction carries the setting.
        await using var inTransaction = Factory(dataSource).OpenSession();
        var transaction = await inTransaction.Begin(api);

        await SetTenantAsync(inTransaction, mine, api);

        await Assert.That(await inTransaction.Get<LedgerEntry, Guid>(api, own)).IsNotNull();

        await transaction.Rollback(api);
    }

    /// <summary>The first command of a tenant's transaction, as the application sends it.</summary>
    private static async Task SetTenantAsync(ISession session, Guid tenant, SessionApi api)
    {
        var text = tenant.ToString();

        var applied = await session
            .CreateSQLQuery($"SELECT set_config('app.tenant_id', {text}, true)")
            .UniqueResult<string>(api);

        await Assert.That(applied).IsEqualTo(text);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
            catalog.Add<LedgerEntryPersistence, LedgerEntry, Guid, LedgerEntrySnapshot>()
        );

    /// <summary>
    /// A role that does not own the table, is no superuser and cannot bypass row-level security,
    /// checked in the catalog so the scenario cannot pass for the wrong reason.
    /// </summary>
    private async Task<LoginRole> RestrictedRoleAsync()
    {
        var role = await LoginRole.CreateAsync(database.DataSource, static name =>
            $"GRANT USAGE ON SCHEMA finance TO {name}; "
            + $"GRANT SELECT, INSERT, UPDATE, DELETE ON finance.ledger_entries TO {name}"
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

    private NpgsqlDataSource DataSourceOf(LoginRole role)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            Username = role.Name,
            Password = role.Password,
        }.ConnectionString;

        return new NpgsqlSlimDataSourceBuilder(connectionString).Build();
    }

    /// <summary>Writes a row as the database's superuser, which row-level security never restricts.</summary>
    private async Task SeedAsync(Guid id, Guid tenant, string memo)
    {
        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO finance.ledger_entries (id, tenant_id, memo) VALUES ($1, $2, $3)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = memo });

        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> MemoAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT memo FROM finance.ledger_entries WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string?)await command.ExecuteScalarAsync();
    }
}
