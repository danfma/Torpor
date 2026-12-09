using System;
using System.Data.Common;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowSecurity;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowSecurity;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.SuppliedConnection;

/// <summary>
/// ADR-0018 against PostgreSQL, in the shape of the first pilot: the application opens its own
/// <c>NpgsqlConnection</c> as a role that row-level security binds, begins its own transaction,
/// sets <c>app.tenant_id</c> for that transaction, writes an outbox row with plain ADO.NET, and
/// wants Torpor's reads and writes in that same transaction. The application commits or rolls back.
/// </summary>
public abstract class SuppliedConnectionScenarios(ScenarioDatabase database)
{
    private const string InsufficientPrivilege = "42501";

    private readonly RowSecurityFixture _fixture = new(database);

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheApplicationRefusesUnsavedWritesBeforeCommittingItsTransaction(
        SessionApi api
    )
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);
        await using var connection = await OpenConnection(dataSource, api);
        await using var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        await using (
            var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction)
        )
        {
            session.FlushMode = FlushMode.Manual;

            await Assert.That(session.State).IsEqualTo(SessionState.Open);
            await Assert.That(session.IsDirty()).IsFalse();

            session.Add(new LedgerEntry(world.Added, world.Mine, "pending"));

            await Assert
                .That(() => RefuseUnsafeCommit(session))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("unsaved writes");

            await Assert.That(await _fixture.MemoAsync(world.Added)).IsNull();

            // Inspection did not flush even into the application's transaction.
            var count = await session
                .CreateSQLQuery(
                    $"SELECT count(*) FROM finance.ledger_entries WHERE id = {world.Added}"
                )
                .UniqueResultAsync<long>();

            await Assert.That(count).IsEqualTo(0);

            await session.Flush(api);

            await Assert.That(session.IsDirty()).IsFalse();

            RefuseUnsafeCommit(session);
        }

        await transaction.CommitAsApplication(api);

        await Assert.That(await _fixture.MemoAsync(world.Added)).IsEqualTo("pending");
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheApplicationCommitsTorporsWritesAndItsOwnOutboxRowTogether(SessionApi api)
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        var factory = RowSecurityFixture.Factory(dataSource);

        await using (var session = Supplied(factory, connection, transaction))
        {
            var own = (await session.Get<LedgerEntry, Guid>(api, world.Own))!;

            await Assert.That(own.Memo).IsEqualTo("own");
            await Assert.That(await session.Get<LedgerEntry, Guid>(api, world.Foreign)).IsNull();

            var both = session
                .Query<LedgerEntry>()
                .Where(LedgerEntryColumns.Id.In(world.Own, world.Foreign));

            var listed = api == SessionApi.Async ? await both.ListAsync() : both.List();

            await Assert.That(listed.Count).IsEqualTo(1);
            await Assert.That(ReferenceEquals(listed[0], own)).IsTrue();

            session.Add(new LedgerEntry(world.Added, world.Mine, "added"));
            own.Annotate("changed");

            var doomed = (await session.Get<LedgerEntry, Guid>(api, world.Doomed))!;

            session.Delete(doomed);
            await session.Flush(api);

            // The application's own SQL, on the same transaction, after Torpor's flush.
            await connection.InsertOutboxAsApplication(transaction, world.Outbox, api);
        }

        await transaction.CommitAsApplication(api);

        await Assert.That(await _fixture.MemoAsync(world.Own)).IsEqualTo("changed");
        await Assert.That(await _fixture.MemoAsync(world.Added)).IsEqualTo("added");
        await Assert.That(await _fixture.MemoAsync(world.Doomed)).IsNull();
        await Assert.That(await _fixture.MemoAsync(world.Foreign)).IsEqualTo("foreign");
        await Assert.That(await OutboxAsync(world.Outbox)).IsTrue();
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheApplicationRollsBackEverythingAndTheSessionDisposesCleanly(SessionApi api)
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction);

        var own = (await session.Get<LedgerEntry, Guid>(api, world.Own))!;

        session.Add(new LedgerEntry(world.Added, world.Mine, "added"));
        own.Annotate("changed");
        session.Delete((await session.Get<LedgerEntry, Guid>(api, world.Doomed))!);
        await session.Flush(api);
        await connection.InsertOutboxAsApplication(transaction, world.Outbox, api);

        await transaction.RollbackAsApplication(api);

        // The session never ended the transaction, so disposing it after the rollback is clean.
        await session.Close(api);

        await Assert.That(await _fixture.MemoAsync(world.Own)).IsEqualTo("own");
        await Assert.That(await _fixture.MemoAsync(world.Added)).IsNull();
        await Assert.That(await _fixture.MemoAsync(world.Doomed)).IsEqualTo("doomed");
        await Assert.That(await OutboxAsync(world.Outbox)).IsFalse();
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushDiscardsTheSessionAndACommitAfterItCommitsNothing(SessionApi api)
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);
        await connection.InsertOutboxAsApplication(transaction, world.Outbox, api);

        var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction);

        // Another tenant's id: the policy's WITH CHECK refuses the row.
        session.Add(new LedgerEntry(world.Added, world.Theirs, "smuggled"));

        var refusal = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refusal!.SqlState).IsEqualTo(InsufficientPrivilege);

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);

        await Assert
            .That(() => RefuseUnsafeCommit(session))
            .Throws<InvalidOperationException>()
            .WithMessage("The session is faulted; refuse the commit.");

        await Assert
            .That(async () => await session.Get<LedgerEntry, Guid>(api, world.Own))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await session.Close(api);

        await Assert
            .That(() => RefuseUnsafeCommit(session))
            .Throws<InvalidOperationException>()
            .WithMessage("The session is closed; refuse the commit.");

        // The pitfall the documentation warns about: PostgreSQL aborted the transaction, and the
        // application's Commit() reports success while committing nothing, the outbox row included.
        await transaction.CommitAsApplication(api);

        await Assert.That(await OutboxAsync(world.Outbox)).IsFalse();
        await Assert.That(await _fixture.MemoAsync(world.Added)).IsNull();
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARollbackAfterAFailedFlushIsClean(SessionApi api)
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction);

        session.Add(new LedgerEntry(world.Added, world.Theirs, "smuggled"));

        await Assert.That(async () => await session.Flush(api)).Throws<PostgresException>();

        await session.Close(api);
        await transaction.RollbackAsApplication(api);

        await Assert.That(await _fixture.MemoAsync(world.Added)).IsNull();
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WhenTorporDisposesFirstTheApplicationsConnectionAndTransactionStillWork(
        SessionApi api
    )
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction);

        session.Add(new LedgerEntry(world.Added, world.Mine, "added"));
        await session.Flush(api);
        await session.Close(api);

        await Assert.That(connection.State).IsEqualTo(System.Data.ConnectionState.Open);

        // The transaction still runs the application's statements, under its tenant setting.
        await connection.InsertOutboxAsApplication(transaction, world.Outbox, api);
        await Assert
            .That(
                await connection.CountVisibleAsApplication(
                    transaction,
                    world.Added,
                    world.Outbox,
                    api
                )
            )
            .IsEqualTo(2L);
        await transaction.CommitAsApplication(api);

        await Assert.That(await _fixture.MemoAsync(world.Added)).IsEqualTo("added");
        await Assert.That(await OutboxAsync(world.Outbox)).IsTrue();
    }

    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WhenTheApplicationEndsFirstTheSessionsNextStatementFailsAndWritesNothing(
        SessionApi api
    )
    {
        var world = await TenantWorld.CreateAsync(_fixture);

        await using var role = world.Role;
        await using var dataSource = _fixture.DataSourceOf(role);

        await using var connection = await OpenConnection(dataSource, api);
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, world.Mine, api);

        var session = Supplied(RowSecurityFixture.Factory(dataSource), connection, transaction);

        var own = (await session.Get<LedgerEntry, Guid>(api, world.Own))!;

        session.Add(new LedgerEntry(world.Added, world.Mine, "never written"));

        await transaction.CommitAsApplication(api);

        await Assert
            .That(async () => await session.Get<LedgerEntry, Guid>(api, world.Doomed))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Transaction is already completed");

        // The refusal came before the driver call, so the session is not discarded yet: an
        // identity-map hit still works.
        await Assert
            .That(await session.Get<LedgerEntry, Guid>(api, world.Own))
            .IsSameReferenceAs(own);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Transaction is already completed");

        await session.Close(api);

        // Nothing ran in autocommit, where the tenant setting would have been gone and the policy
        // would have refused the row anyway: the entry is simply absent.
        await Assert.That(await _fixture.MemoAsync(world.Added)).IsNull();
    }

    private static void RefuseUnsafeCommit(ISession session)
    {
        if (session.State == SessionState.Faulted)
        {
            throw new InvalidOperationException("The session is faulted; refuse the commit.");
        }

        if (session.State == SessionState.Closed)
        {
            throw new InvalidOperationException("The session is closed; refuse the commit.");
        }

        if (session.IsDirty())
        {
            throw new InvalidOperationException(
                "The session holds unsaved writes; refuse the commit."
            );
        }
    }

    private static ISession Supplied(
        SessionFactory factory,
        NpgsqlConnection connection,
        DbTransaction transaction
    ) => factory.WithOptions().Connection(connection).Transaction(transaction).OpenSession();

    private static async Task<NpgsqlConnection> OpenConnection(
        NpgsqlDataSource dataSource,
        SessionApi api
    ) =>
        api == SessionApi.Sync
            ? dataSource.OpenConnection()
            : await dataSource.OpenConnectionAsync();

    private async Task<bool> OutboxAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT count(*) FROM finance.outbox WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (long)(await command.ExecuteScalarAsync())! == 1L;
    }

    /// <summary>The rows and the role of one scenario: two tenants, the tenant's rows and the new ids.</summary>
    private sealed record TenantWorld(
        LoginRole Role,
        Guid Mine,
        Guid Theirs,
        Guid Own,
        Guid Doomed,
        Guid Foreign,
        Guid Added,
        Guid Outbox
    )
    {
        public static async Task<TenantWorld> CreateAsync(RowSecurityFixture fixture)
        {
            var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
            var (own, doomed, foreign) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

            await fixture.SeedAsync(own, mine, "own");
            await fixture.SeedAsync(doomed, mine, "doomed");
            await fixture.SeedAsync(foreign, theirs, "foreign");

            return new TenantWorld(
                await fixture.RestrictedRoleAsync(),
                mine,
                theirs,
                own,
                doomed,
                foreign,
                Guid.NewGuid(),
                Guid.NewGuid()
            );
        }
    }
}
