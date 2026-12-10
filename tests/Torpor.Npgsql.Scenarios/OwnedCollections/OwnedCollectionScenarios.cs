using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowSecurity;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowSecurity;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

/// <summary>
/// Collections that own their key column (ADR-0019) against a real PostgreSQL: the tables the first
/// user has (<c>tenant_id</c> and <c>dossier_id</c> both NOT NULL, a composite foreign key
/// <c>(tenant_id, dossier_id)</c>, row-level security through a transaction-local setting, the parent
/// and one child versioned by <c>xmin</c>), and the rule that every update and delete checks its
/// affected rows, which row-level security makes visible. A suite inherits them with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class OwnedCollectionScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS custody;
        CREATE TABLE IF NOT EXISTS custody.dossiers (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL, title text NOT NULL,
            UNIQUE (tenant_id, id)
        );
        CREATE TABLE IF NOT EXISTS custody.annexes (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL, note text NOT NULL,
            dossier_id uuid NOT NULL,
            FOREIGN KEY (tenant_id, dossier_id) REFERENCES custody.dossiers (tenant_id, id)
        );
        CREATE TABLE IF NOT EXISTS custody.clauses (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL, text text NOT NULL,
            dossier_id uuid NOT NULL,
            FOREIGN KEY (tenant_id, dossier_id) REFERENCES custody.dossiers (tenant_id, id)
        );
        ALTER TABLE custody.dossiers ENABLE ROW LEVEL SECURITY;
        ALTER TABLE custody.dossiers FORCE ROW LEVEL SECURITY;
        ALTER TABLE custody.annexes ENABLE ROW LEVEL SECURITY;
        ALTER TABLE custody.annexes FORCE ROW LEVEL SECURITY;
        ALTER TABLE custody.clauses ENABLE ROW LEVEL SECURITY;
        ALTER TABLE custody.clauses FORCE ROW LEVEL SECURITY;
        DROP POLICY IF EXISTS tenant_isolation ON custody.dossiers;
        CREATE POLICY tenant_isolation ON custody.dossiers
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
        DROP POLICY IF EXISTS tenant_isolation ON custody.annexes;
        CREATE POLICY tenant_isolation ON custody.annexes
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
        DROP POLICY IF EXISTS tenant_isolation ON custody.clauses;
        CREATE POLICY tenant_isolation ON custody.clauses
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
        """;

    /// <summary>The row-level security scenarios share one key, because role grants and drops from two tests at once fail with "tuple concurrently updated".</summary>
    private const string Grants = RowSecurityFixture.Grants;

    private const string ForeignKeyViolation = "23503";

    private readonly RowSecurityFixture _rowSecurity = new(database);

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AParentAndItsChildrenInsertInOneFlushAndTheRowsCarryTheKey(SessionApi api)
    {
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());
        var (annex, other, clause) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using var session = Factory(database.DataSource).OpenSession();
        var dossier = new Dossier(id, tenant, "estate");

        dossier.Annexes.Add(new Annex(annex, tenant, "deed"));
        dossier.Annexes.Add(new Annex(other, tenant, "will"));
        dossier.Clauses.Add(new Clause(clause, tenant, "heirs"));
        session.Add(dossier);
        await session.Flush(api);

        await Assert.That(await CountAsync("annexes", id)).IsEqualTo(2L);
        await Assert.That(await CountAsync("clauses", id)).IsEqualTo(1L);

        // The versions of the versioned rows came back from the INSERTs.
        await Assert.That(dossier.RowVersion).IsNotEqualTo(0u);
        await Assert.That(dossier.Clauses.Single().RowVersion).IsNotEqualTo(0u);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAChildDeletesItsRowAndTheOthersKeepTheirKey(SessionApi api)
    {
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());
        var (kept, removed) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedAsync(id, tenant, kept, removed);

        await using var session = Factory(database.DataSource).OpenSession();
        var dossier = (await session.Get<Dossier, Guid>(api, id))!;

        await session.Initialize(api, dossier.Annexes);
        dossier.Annexes.Remove(dossier.Annexes.Single(annex => annex.Id == removed));
        await session.Flush(api);

        await Assert.That(await CountAsync("annexes", id)).IsEqualTo(1L);
        await Assert.That(await KeyOfAsync(kept)).IsEqualTo(id);
        await Assert.That(await KeyOfAsync(removed)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingTheParentDeletesItsChildrenFirst(SessionApi api)
    {
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedAsync(id, tenant, Guid.NewGuid(), Guid.NewGuid());

        await using var session = Factory(database.DataSource).OpenSession();

        session.Delete((await session.Get<Dossier, Guid>(api, id))!);
        await session.Flush(api);

        await Assert.That(await CountAsync("annexes", id)).IsEqualTo(0L);
        await Assert.That(await CountDossiersAsync(id)).IsEqualTo(0L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task BatchedAndFetchedLoadsReturnEachParentItsOwnChildren(SessionApi api)
    {
        var tenant = Guid.NewGuid();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var (a1, a2, a3) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedAsync(first, tenant, a1, a2);
        await SeedAsync(second, tenant, a3);

        await using var dataSource = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
            .EnableArrays()
            .Build();

        // A batched lazy load: both parents are tracked, so one statement serves both collections.
        await using (var session = Factory(dataSource).OpenSession())
        {
            var one = (await session.Get<Dossier, Guid>(api, first))!;
            var two = (await session.Get<Dossier, Guid>(api, second))!;

            await session.Initialize(api, one.Annexes);

            await Assert
                .That(
                    one.Annexes.Select(annex => annex.Id)
                        .Order()
                        .SequenceEqual(new[] { a1, a2 }.Order())
                )
                .IsTrue();

            await Assert.That(two.Annexes.Select(annex => annex.Id).SequenceEqual([a3])).IsTrue();
        }

        // A fetched collection.
        await using (var session = Factory(dataSource).OpenSession())
        {
            var criteria = session
                .Query<Dossier>()
                .Where(DossierColumns.Id.In(first, second))
                .Fetch(DossierAssociations.Annexes);

            var listed = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

            await Assert.That(listed.Single(d => d.Id == first).Annexes).Count().IsEqualTo(2);
            await Assert.That(listed.Single(d => d.Id == second).Annexes).Count().IsEqualTo(1);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildWithAnotherTenantsIdFailsTheCompositeForeignKey(SessionApi api)
    {
        var (tenant, theirs, id) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using var session = Factory(database.DataSource).OpenSession();
        var dossier = new Dossier(id, tenant, "estate");

        dossier.Annexes.Add(new Annex(Guid.NewGuid(), theirs, "foreign"));
        session.Add(dossier);

        var refusal = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refusal!.SqlState).IsEqualTo(ForeignKeyViolation);
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowHiddenFromTheSessionByRowLevelSecurityMakesAChildsUpdateThrow(
        SessionApi api
    )
    {
        var (mine, theirs, id, annex) = (
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid()
        );

        await SeedAsync(id, mine, annex);

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = _rowSecurity.DataSourceOf(role);
        await using var connection = await OpenAsync(dataSource, api);
        var transaction = await connection.BeginTransactionAsync();
        await using var session = Supplied(dataSource, connection, transaction);

        await SetTenantAsync(session, mine, api);

        var dossier = (await session.Get<Dossier, Guid>(api, id))!;

        await session.Initialize(api, dossier.Annexes);

        // The tenant changes behind the session, so the row it holds is hidden from its next write.
        await SetTenantAsync(session, theirs, api);
        dossier.Annexes.Single().Reword("changed");

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Annex));
        await Assert.That(stale.Identifier).IsEqualTo(annex);

        await transaction.RollbackAsync();
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildAddedToARootMadeInvisibleByRowSecurityIsAStaleGuardAndWritesNoChild(
        SessionApi api
    )
    {
        var (mine, theirs, id) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedAsync(id, mine);

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = _rowSecurity.DataSourceOf(role);
        await using var connection = await OpenAsync(dataSource, api);
        var transaction = await connection.BeginTransactionAsync();
        await using var session = Supplied(dataSource, connection, transaction);

        await SetTenantAsync(session, mine, api);

        var dossier = (await session.Get<Dossier, Guid>(api, id))!;

        // The tenant changes behind the session, so the root is hidden from the guard (ADR-0024).
        await SetTenantAsync(session, theirs, api);
        dossier.Annexes.Add(new Annex(Guid.NewGuid(), mine, "late"));

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Dossier));
        await Assert.That(stale.Identifier).IsEqualTo(id);

        await transaction.RollbackAsync();

        await Assert.That(await CountAsync("annexes", id)).IsEqualTo(0L);
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowOfAnotherTenantWithAGuessedIdMakesADeleteThrow(SessionApi api)
    {
        var (mine, theirs, id, annex) = (
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid()
        );

        await SeedAsync(id, theirs, annex);

        await using var role = await RestrictedRoleAsync();
        await using var dataSource = _rowSecurity.DataSourceOf(role);
        await using var connection = await OpenAsync(dataSource, api);
        var transaction = await connection.BeginTransactionAsync();
        await using var session = Supplied(dataSource, connection, transaction);

        await SetTenantAsync(session, mine, api);

        // The session never saw the row: it deletes by the identifier it was given.
        session.Delete(new Annex(annex, theirs, "guessed"));

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await transaction.RollbackAsync();

        await Assert.That(await KeyOfAsync(annex)).IsEqualTo(id);
    }

    [Test]
    [NotInParallel(Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedEntityThatIsNoChildThrowsOnAHiddenRowToo(SessionApi api)
    {
        var (mine, theirs, hidden, loaded) = (
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid()
        );

        await _rowSecurity.SeedAsync(hidden, theirs, "foreign");
        await _rowSecurity.SeedAsync(loaded, mine, "own");

        await using var role = await _rowSecurity.RestrictedRoleAsync();
        await using var dataSource = _rowSecurity.DataSourceOf(role);
        await using var connection = await OpenAsync(dataSource, api);
        var transaction = await connection.BeginTransactionAsync();
        await using var session = Supplied(dataSource, connection, transaction);

        await SetTenantAsync(session, mine, api);

        var entry = (await session.Get<LedgerEntry, Guid>(api, loaded))!;

        await SetTenantAsync(session, theirs, api);
        entry.Annotate("changed");

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await transaction.RollbackAsync();
    }

    private async Task<LoginRole> RestrictedRoleAsync()
    {
        var role = await LoginRole.CreateAsync(database.DataSource, static name =>
            $"GRANT USAGE ON SCHEMA custody TO {name}; "
            + $"GRANT SELECT, INSERT, UPDATE, DELETE ON custody.dossiers, custody.annexes, custody.clauses TO {name}"
        );

        await using var command = database.DataSource.CreateCommand(
            """
            SELECT NOT r.rolsuper AND NOT r.rolbypassrls AND c.relowner <> r.oid
                AND c.relrowsecurity AND c.relforcerowsecurity
            FROM pg_roles r, pg_class c
            WHERE r.rolname = $1 AND c.oid = 'custody.annexes'::regclass
            """
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = role.Name });

        await Assert.That((bool)(await command.ExecuteScalarAsync())!).IsTrue();

        return role;
    }

    /// <summary>Seeds a dossier and annexes as the database's superuser, which row-level security never restricts.</summary>
    private async Task SeedAsync(Guid dossier, Guid tenant, params Guid[] annexes)
    {
        await ExecuteAsync(
            "INSERT INTO custody.dossiers (id, tenant_id, title) VALUES ($1, $2, 'seeded')",
            dossier,
            tenant
        );

        foreach (var annex in annexes)
        {
            await ExecuteAsync(
                "INSERT INTO custody.annexes (id, tenant_id, note, dossier_id) VALUES ($1, $2, 'seeded', $3)",
                annex,
                tenant,
                dossier
            );
        }
    }

    private async Task ExecuteAsync(string sql, params Guid[] values)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = value });
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table, Guid dossier)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM custody.{table} WHERE dossier_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = dossier });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> CountDossiersAsync(Guid dossier)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT count(*) FROM custody.dossiers WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = dossier });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<Guid?> KeyOfAsync(Guid annex)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT dossier_id FROM custody.annexes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = annex });

        return (Guid?)await command.ExecuteScalarAsync();
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<DossierPersistence, Dossier, Guid, DossierSnapshot>();
            catalog.Add<AnnexPersistence, Annex, Guid, AnnexSnapshot>();
            catalog.Add<ClausePersistence, Clause, Guid, ClauseSnapshot>();
            catalog.Add<LedgerEntryPersistence, LedgerEntry, Guid, LedgerEntrySnapshot>();
        });

    private static ISession Supplied(
        NpgsqlDataSource dataSource,
        NpgsqlConnection connection,
        System.Data.Common.DbTransaction transaction
    ) =>
        Factory(dataSource)
            .WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

    private static async Task<NpgsqlConnection> OpenAsync(
        NpgsqlDataSource dataSource,
        SessionApi api
    ) =>
        api == SessionApi.Sync
            ? dataSource.OpenConnection()
            : await dataSource.OpenConnectionAsync();

    private static async Task SetTenantAsync(ISession session, Guid tenant, SessionApi api)
    {
        var text = tenant.ToString();

        var applied = await session
            .CreateSQLQuery($"SELECT set_config('app.tenant_id', {text}, true)")
            .UniqueResult<string>(api);

        await Assert.That(applied).IsEqualTo(text);
    }
}
