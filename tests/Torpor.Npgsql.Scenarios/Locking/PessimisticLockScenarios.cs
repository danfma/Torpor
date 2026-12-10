using System;
using System.Data.Common;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowSecurity;
using Torpor.Npgsql.Scenarios.SuppliedConnection;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.Locking;
using Torpor.Testing.Publishing.RowSecurity;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Locking;

/// <summary>
/// Pessimistic locking (<c>LockMode</c>, ADR-0020) against a real PostgreSQL, with two connections:
/// the session under test holds a lock in its transaction, and a rival with a short
/// <c>lock_timeout</c> either succeeds without waiting or fails with <c>55P03</c>, so no scenario sleeps to
/// know which. An account has <c>xmin</c> as its version, a full unique constraint on its code and
/// a partial unique index on its alias; movements reference it. A suite inherits the scenarios with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class PessimisticLockScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS lock_accounts (
            id uuid PRIMARY KEY, holder text NOT NULL, code text NOT NULL UNIQUE, alias text NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS lock_accounts_alias
            ON lock_accounts (alias) WHERE alias IS NOT NULL;
        CREATE TABLE IF NOT EXISTS lock_movements (
            id uuid PRIMARY KEY,
            account_id uuid NOT NULL REFERENCES lock_accounts (id),
            memo text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS lock_tickets (
            id uuid PRIMARY KEY, label text NOT NULL, version int NOT NULL DEFAULT 0
        );
        """;

    private const string RollbackOnly = "rollback-only";

    /// <summary>
    /// The <c>lock_timeout</c> of a session whose statement must not wait at all: long enough that
    /// only a statement that really waits reaches it, so a lost <c>NOWAIT</c> fails instead of hanging.
    /// </summary>
    private static readonly TimeSpan LongPatience = TimeSpan.FromSeconds(20);

    private readonly RowSecurityFixture _fixture = new(database);

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowLockedByGetRefusesARivalsUpdateUntilTheTransactionCommits(SessionApi api)
    {
        var id = await SeedAccountAsync("locked");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = await session.Get<Account, Guid>(api, id, LockMode.Upgrade);

        await Assert.That(account!.Holder).IsEqualTo("locked");
        await AssertLockNotAvailable(() => rival.RenameAsync(id, "rival"));

        await transaction.Commit(api);

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);
        await Assert.That(await HolderAsync(id)).IsEqualTo("rival");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpgradeNoWaitFailsAtOnceAgainstARowARivalHoldsAndTheTransactionIsRollbackOnly(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("held");

        await using var rival = LockRival.Open(database);
        await using var held = await rival.HoldAccountAsync(id);
        await using var patient = LockRival.Impatient(database, LongPatience);
        await using var session = Factory(patient).OpenSession();
        var transaction = await session.Begin(api);

        var refused = await Assert
            .That(async () => await session.Get<Account, Guid>(api, id, LockMode.UpgradeNoWait))
            .Throws<PostgresException>();

        // NOWAIT's refusal, at once; the timeout's would be "canceling statement due to lock timeout".
        await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
        await Assert.That(refused.MessageText).Contains("could not obtain lock on row");

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LockWithUpgradeNoWaitFailsAtOnceForATrackedEntityARivalHolds(SessionApi api)
    {
        var id = await SeedAccountAsync("held");

        await using var rival = LockRival.Open(database);
        await using var patient = LockRival.Impatient(database, LongPatience);
        await using var session = Factory(patient).OpenSession();
        var transaction = await session.Begin(api);

        var account = await session.Get<Account, Guid>(api, id);

        await using var held = await rival.HoldAccountAsync(id);

        var refused = await Assert
            .That(async () => await session.Lock(api, account!, LockMode.UpgradeNoWait))
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
        await Assert.That(refused.MessageText).Contains("could not obtain lock on row");

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);
    }

    /// <summary>Requirement 5 for a database-generated version: the tracked entity goes to the database and its <c>xmin</c> is verified.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedEntityWhoseRowARivalChangedIsStaleUnderALockedGetAndKeepsItsState(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("loaded");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);

        var stale = await Assert
            .That(async () => await session.Get<Account, Guid>(api, id, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Account));
        await Assert.That(stale.Identifier).IsEqualTo(id);
        await Assert.That(account.Holder).IsEqualTo("loaded");
        await Assert.That(account.RowVersion).IsEqualTo(loaded);
        await Assert.That(await session.Get<Account, Guid>(api, id)).IsSameReferenceAs(account);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);
    }

    /// <summary>The same for a counter version: an order of the Ordering sample.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedEntityWithACounterVersionARivalChangedIsStaleUnderALockedGet(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "loaded");

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;

        await ExecuteAsync(
            "UPDATE orders SET notes = 'rival', version = version + 1 WHERE id = $1",
            id
        );

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(id), LockMode.Upgrade)
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(order.Notes).IsEqualTo("loaded");
        await Assert.That(order.Version).IsEqualTo(0);
    }

    /// <summary>A tracked entity nobody changed is locked where it stands: the verification finds its row.</summary>
    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task ATrackedEntityNobodyChangedIsLockedWithEachMode(
        SessionApi api,
        LockMode lockMode
    )
    {
        var id = await SeedAccountAsync("loaded");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        await using var transaction = await session.Begin(api);

        var account = await session.Get<Account, Guid>(api, id);
        var locked = await session.Get<Account, Guid>(api, id, lockMode);

        await session.Lock(api, account!, lockMode);

        await Assert.That(locked).IsSameReferenceAs(account);
        await AssertLockNotAvailable(() => rival.RenameAsync(id, "rival"));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedCriteriaPageLocksTheRowsItReturnsAndNotARowOutsideThePage(
        SessionApi api
    )
    {
        var first = await SeedAccountAsync("page-1");
        var second = await SeedAccountAsync("page-2");
        var outside = await SeedAccountAsync("page-3");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        await using var transaction = await session.Begin(api);

        var page = await List(
            session
                .Query<Account>()
                .Where(AccountColumns.Id.In(first, second, outside))
                .OrderBy(AccountColumns.Holder)
                .Take(2)
                .SetLockMode(LockMode.Upgrade),
            api
        );

        await Assert.That(page.Count).IsEqualTo(2);
        await Assert.That(page[0].Id).IsEqualTo(first);
        await Assert.That(page[1].Id).IsEqualTo(second);
        await AssertLockNotAvailable(() => rival.RenameAsync(first, "rival"));
        await AssertLockNotAvailable(() => rival.RenameAsync(second, "rival"));
        await Assert.That(await rival.RenameAsync(outside, "rival")).IsEqualTo(1);
    }

    /// <summary>
    /// The two strengths against a foreign key (ADR-0020, N1 and N2): under the no-key lock a rival
    /// inserts a row that references the locked one without waiting, and cannot update it; under the
    /// exclusive lock the same insert waits.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task TheNoKeyLockLetsARivalInsertAReferencingRowAndTheExclusiveLockDoesNot(
        SessionApi api,
        bool throughCriteria
    )
    {
        var spared = await SeedAccountAsync("no-key");
        var exclusive = await SeedAccountAsync("exclusive");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        await using var transaction = await session.Begin(api);

        await LockAsync(session, spared, LockMode.UpgradeNoKey, throughCriteria, api);
        await LockAsync(session, exclusive, LockMode.Upgrade, throughCriteria, api);

        await Assert.That(await rival.InsertMovementAsync(spared)).IsEqualTo(1);
        await AssertLockNotAvailable(() => rival.RenameAsync(spared, "rival"));
        await AssertLockNotAvailable(() => rival.InsertMovementAsync(exclusive));
    }

    /// <summary>
    /// What the no-key lock does not hold (N4): a rival inserted a referencing row and did not
    /// commit, so deleting the locked root needs the stronger lock and waits for the rival.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderTheNoKeyLockADeleteWaitsForARivalThatInsertedAReferencingRow(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("root");

        await using var rival = LockRival.Open(database);
        await using var impatient = LockRival.Impatient(database, LockRival.Patience);
        await using var session = Factory(impatient).OpenSession();
        await using var transaction = await session.Begin(api);

        var account = await session.Get<Account, Guid>(api, id, LockMode.UpgradeNoKey);

        await using var movement = await rival.HoldMovementAsync(id);

        session.Delete(account!);

        var refused = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
    }

    /// <summary>
    /// Which columns need the stronger lock (N6 and N7), under the same rival and a short
    /// <c>lock_timeout</c> on the session: the update of the alias, only in a partial unique index,
    /// does not wait; the update of the code, a full unique constraint no foreign key references,
    /// waits for the rival and fails.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderTheNoKeyLockAPartialIndexColumnUpdatesAtOnceAndAUniqueColumnWaits(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("root");

        await using var rival = LockRival.Open(database);
        await using var impatient = LockRival.Impatient(database, LockRival.Patience);
        await using var session = Factory(impatient).OpenSession();
        await using var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id, LockMode.UpgradeNoKey))!;

        await using var movement = await rival.HoldMovementAsync(id);

        account.CallIt(UniqueText("alias"));
        await session.Flush(api);

        account.Recode(UniqueText("code"));

        var refused = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
    }

    /// <summary>
    /// The version under the lock, end to end (N3 and N5), an environment pin: it fails if
    /// PostgreSQL ever changes <c>xmin</c> on a row lock. The row's <c>xmax</c> is the session's own
    /// transaction right after the lock, so the lock statement was sent by this transaction; then a
    /// rival references the row and stays open, and the versioned update of a column of no unique
    /// index still finds its row, without waiting.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheVersionedUpdateUnderTheNoKeyLockFindsItsRowWhileARivalReferencesIt(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("root");

        await using var rival = LockRival.Open(database);
        await using var impatient = LockRival.Impatient(database, LockRival.Patience);
        await using var session = Factory(impatient).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await session.Get<Account, Guid>(api, id, LockMode.UpgradeNoKey);

        await Assert.That(await LockedByThisTransactionAsync(session, id, api)).IsTrue();
        await Assert.That(await XminAsync(id)).IsEqualTo(loaded);

        await using var movement = await rival.HoldMovementAsync(id);

        account.Rename("renamed under the lock");
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(await HolderAsync(id)).IsEqualTo("renamed under the lock");
        await Assert.That(account.RowVersion).IsNotEqualTo(loaded);
        await Assert.That(await XminAsync(id)).IsEqualTo(account.RowVersion);
    }

    /// <summary>The same under the exclusive lock, with no rival: the lock leaves <c>xmin</c> as it was.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheVersionedUpdateUnderTheExclusiveLockFindsItsRow(SessionApi api)
    {
        var id = await SeedAccountAsync("root");

        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await session.Get<Account, Guid>(api, id, LockMode.Upgrade);

        await Assert.That(await LockedByThisTransactionAsync(session, id, api)).IsTrue();
        await Assert.That(await XminAsync(id)).IsEqualTo(loaded);

        account.Rename("renamed under the lock");
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(await HolderAsync(id)).IsEqualTo("renamed under the lock");
        await Assert.That(await XminAsync(id)).IsEqualTo(account.RowVersion);
    }

    /// <summary>
    /// An entity this transaction inserted and then updated holds the version each write returned,
    /// so its lock finds the row: the verification compares the <c>xmin</c> of the session's own writes.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityWrittenInThisTransactionIsLockedWhereItStands(SessionApi api)
    {
        var account = new Account(Guid.NewGuid(), "added", UniqueText("code"));

        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        session.Add(account);

        await Assert
            .That(await session.Get<Account, Guid>(api, account.Id, LockMode.Upgrade))
            .IsSameReferenceAs(account);

        await session.Flush(api);
        await session.Lock(api, account, LockMode.UpgradeNoKey);

        account.Rename("renamed");
        await session.Flush(api);

        await Assert
            .That(await session.Get<Account, Guid>(api, account.Id, LockMode.Upgrade))
            .IsSameReferenceAs(account);

        await transaction.Commit(api);

        await Assert.That(await HolderAsync(account.Id)).IsEqualTo("renamed");
        await Assert.That(await XminAsync(account.Id)).IsEqualTo(account.RowVersion);
    }

    /// <summary>A lock is refused where it would be released before the caller sees the row: nothing is sent.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WithoutATransactionALockIsRefusedAndTheRowStaysFree(SessionApi api)
    {
        var id = await SeedAccountAsync("free");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();

        await Assert
            .That(async () => await session.Get<Account, Guid>(api, id, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);
    }

    /// <summary>
    /// Requirement 5 under row-level security, in a session over the application's transaction:
    /// a row the policy hides is no row, so its locked <c>Get</c> gives null, and the tenant's own
    /// row is read with the lock.
    /// </summary>
    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderRowSecurityALockedGetOfAnotherTenantsRowGivesNull(SessionApi api)
    {
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var (own, foreign) = (Guid.NewGuid(), Guid.NewGuid());

        await _fixture.SeedAsync(own, mine, "own");
        await _fixture.SeedAsync(foreign, theirs, "foreign");

        await using var role = await _fixture.RestrictedRoleAsync();
        await using var dataSource = _fixture.DataSourceOf(role);
        await using var connection = await dataSource.OpenConnectionAsync();
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, mine, api);

        await using var session = Supplied(dataSource, connection, transaction);

        await Assert
            .That(await session.Get<LedgerEntry, Guid>(api, foreign, LockMode.Upgrade))
            .IsNull();

        var entry = await session.Get<LedgerEntry, Guid>(api, own, LockMode.Upgrade);

        await Assert.That(entry!.Memo).IsEqualTo("own");

        await transaction.RollbackAsApplication(api);
    }

    /// <summary>A tracked row the policy no longer shows is a stale lock, not a null: the session still holds its instance.</summary>
    [Test]
    [NotInParallel(RowSecurityFixture.Grants)]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderRowSecurityATrackedRowMadeInvisibleIsStaleAndTheSessionIsDiscarded(
        SessionApi api
    )
    {
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var own = Guid.NewGuid();

        await _fixture.SeedAsync(own, mine, "own");

        await using var role = await _fixture.RestrictedRoleAsync();
        await using var dataSource = _fixture.DataSourceOf(role);
        await using var connection = await dataSource.OpenConnectionAsync();
        var transaction = await connection.BeginAsApplication(api);

        await connection.SetTenantAsApplication(transaction, mine, api);

        await using var session = Supplied(dataSource, connection, transaction);

        var entry = await session.Get<LedgerEntry, Guid>(api, own);

        await connection.SetTenantAsApplication(transaction, theirs, api);

        var stale = await Assert
            .That(async () => await session.Get<LedgerEntry, Guid>(api, own, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo(own);
        await Assert.That(entry!.Memo).IsEqualTo("own");

        await Assert
            .That(async () => await session.Get<LedgerEntry, Guid>(api, own))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await transaction.RollbackAsApplication(api);
    }

    /// <summary>
    /// <c>LockMode.Force</c> of a counter version (ADR-0020, Amendment 4): the explicit increment
    /// reaches the database and the entity, and a second session that loaded the old version fails
    /// its own write.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceIncrementsACounterVersionAndASessionThatLoadedTheOldOneIsStale(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "loaded");

        await using var session = scenario.Factory.OpenSession();
        await using var other = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;
        var behind = (await other.Get<Order, OrderId>(api, OrderId.From(id)))!;

        await session.Lock(api, order, LockMode.Force);

        await Assert.That(order.Version).IsEqualTo(1);

        // Another connection sees the row as committed: the increment is the transaction's until it ends.
        await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(0);

        await transaction.Commit(api);

        await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(1);

        behind.Annotate("late");

        await Assert.That(async () => await other.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That((await scenario.Orders.FindAsync(id))!.Notes).IsEqualTo("loaded");
    }

    /// <summary>The same for <c>xmin</c>: the version in memory is the one the statement returned, which is the row's.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceIncrementsAnXminVersionAndASessionThatLoadedTheOldOneIsStale(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("loaded");

        await using var session = Factory(database.DataSource).OpenSession();
        await using var other = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var behind = (await other.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await session.Lock(api, account, LockMode.Force);

        await Assert.That(account.RowVersion).IsNotEqualTo(loaded);

        await transaction.Commit(api);

        await Assert.That(await XminAsync(id)).IsEqualTo(account.RowVersion);

        behind.Rename("late");

        await Assert.That(async () => await other.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await HolderAsync(id)).IsEqualTo("loaded");
    }

    /// <summary><c>Get</c> of a tracked entity takes the same statement and returns the same instance.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceThroughGetOfATrackedEntityIncrementsItsVersion(SessionApi api)
    {
        var id = await SeedAccountAsync("loaded");

        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await Assert
            .That(await session.Get<Account, Guid>(api, id, LockMode.Force))
            .IsSameReferenceAs(account);

        await Assert.That(account.RowVersion).IsNotEqualTo(loaded);

        await transaction.Commit(api);

        await Assert.That(await XminAsync(id)).IsEqualTo(account.RowVersion);
    }

    /// <summary>A row a rival updated since the entity was loaded: stale, the version in memory is unchanged and the transaction is rollback-only.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceOfAnXminRowARivalUpdatedIsStaleAndKeepsTheVersion(SessionApi api)
    {
        var id = await SeedAccountAsync("loaded");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);

        var stale = await Assert
            .That(async () => await session.Lock(api, account, LockMode.Force))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Account));
        await Assert.That(stale.Identifier).IsEqualTo(id);
        await Assert.That(account.RowVersion).IsEqualTo(loaded);
        await Assert.That(account.Holder).IsEqualTo("loaded");

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);

        await Assert.That(await HolderAsync(id)).IsEqualTo("rival");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceOfACounterRowARivalUpdatedIsStaleAndKeepsTheVersion(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "loaded");

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;

        await ExecuteAsync(
            "UPDATE orders SET notes = 'rival', version = version + 1 WHERE id = $1",
            id
        );

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Force))
            .Throws<StaleObjectStateException>();

        await Assert.That(order.Version).IsEqualTo(0);
        await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(1);
    }

    /// <summary>A row a rival deleted: stale too, with the version in memory unchanged.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceOfARowARivalDeletedIsStaleAndKeepsTheVersion(SessionApi api)
    {
        var id = await SeedAccountAsync("doomed");

        await using var session = Factory(database.DataSource).OpenSession();
        await using var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await ExecuteAsync("DELETE FROM lock_accounts WHERE id = $1", id);

        await Assert
            .That(async () => await session.Get<Account, Guid>(api, id, LockMode.Force))
            .Throws<StaleObjectStateException>();

        await Assert.That(account.RowVersion).IsEqualTo(loaded);
    }

    /// <summary>
    /// A column change flushed after the force in the same transaction is an ordinary checked
    /// update against the version the force wrote, and increments again: the counter ends at +2.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AColumnChangeFlushedAfterForceCommitsAndTheCounterEndsTwoAbove(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "loaded");

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;

        order.Annotate("changed");
        await session.Lock(api, order, LockMode.Force);
        await session.Flush(api);
        await transaction.Commit(api);

        var row = (await scenario.Orders.FindAsync(id))!;

        await Assert.That(row.Notes).IsEqualTo("changed");
        await Assert.That(row.Version).IsEqualTo(2);
        await Assert.That(order.Version).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AColumnChangeFlushedAfterForceOfAnXminEntityCommitsWithTheRowsVersion(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("loaded");

        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;

        await session.Lock(api, account, LockMode.Force);

        account.Rename("changed");
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(await HolderAsync(id)).IsEqualTo("changed");
        await Assert.That(await XminAsync(id)).IsEqualTo(account.RowVersion);
    }

    /// <summary>
    /// What the lock of a force holds (the update lock of a statement that changes no key): a
    /// rival's update of the row fails with <c>55P03</c> until the transaction commits, while a
    /// rival's insert of a row that references it does not wait.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheLockOfAForceRefusesARivalsUpdateButNotAReferencingInsert(SessionApi api)
    {
        var id = await SeedAccountAsync("forced");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;

        await session.Lock(api, account, LockMode.Force);

        await AssertLockNotAvailable(() => rival.RenameAsync(id, "rival"));
        await Assert.That(await rival.InsertMovementAsync(id)).IsEqualTo(1);

        await transaction.Commit(api);

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);
        await Assert.That(await HolderAsync(id)).IsEqualTo("rival");
    }

    /// <summary>
    /// Two <c>xmin</c> writes of one transaction return the same value, so a second force does not
    /// move the version again: both succeed and agree, and a session that loaded the old version is
    /// still stale.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoForcesOfAnXminEntityInOneTransactionReturnTheSameVersion(SessionApi api)
    {
        var id = await SeedAccountAsync("loaded");

        await using var session = Factory(database.DataSource).OpenSession();
        await using var other = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var account = (await session.Get<Account, Guid>(api, id))!;
        var behind = (await other.Get<Account, Guid>(api, id))!;
        var loaded = account.RowVersion;

        await session.Lock(api, account, LockMode.Force);

        var first = account.RowVersion;

        await session.Lock(api, account, LockMode.Force);

        await Assert.That(first).IsNotEqualTo(loaded);
        await Assert.That(account.RowVersion).IsEqualTo(first);

        await transaction.Commit(api);

        await Assert.That(await XminAsync(id)).IsEqualTo(first);

        behind.Rename("late");

        await Assert.That(async () => await other.Flush(api)).Throws<StaleObjectStateException>();
    }

    /// <summary>
    /// An identifier altered in memory is refused before any statement: the statement would bind
    /// the entity's current key and increment another row. Two rows share a version, so a write to
    /// the wrong one would not even be stale.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForceOfAnEntityWhoseIdentifierWasAlteredTouchesNoRow(SessionApi api)
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedTicketAsync(first);
        await SeedTicketAsync(second);

        await using var session = Factory(database.DataSource).OpenSession();
        await using var transaction = await session.Begin(api);

        var ticket = (await session.Get<Ticket, Guid>(api, first))!;

        ticket.ChangeIdTo(second);

        await Assert
            .That(async () => await session.Lock(api, ticket, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was altered");

        await Assert
            .That(async () => await session.Get<Ticket, Guid>(api, first, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was altered");

        await Assert.That(ticket.Version).IsEqualTo(0);
        await Assert.That(await TicketVersionAsync(first)).IsEqualTo(0);
        await Assert.That(await TicketVersionAsync(second)).IsEqualTo(0);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>();
            catalog.Add<TicketPersistence, Ticket, Guid, TicketSnapshot>();
        });

    private static ISession Supplied(
        NpgsqlDataSource dataSource,
        NpgsqlConnection connection,
        DbTransaction transaction
    ) =>
        RowSecurityFixture
            .Factory(dataSource)
            .WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

    /// <summary>Locks one account through <c>Get</c> or through a criteria by its identifier.</summary>
    private static async Task LockAsync(
        ISession session,
        Guid id,
        LockMode lockMode,
        bool throughCriteria,
        SessionApi api
    )
    {
        if (!throughCriteria)
        {
            await Assert.That(await session.Get<Account, Guid>(api, id, lockMode)).IsNotNull();

            return;
        }

        var locked = await List(
            session.Query<Account>().Where(AccountColumns.Id.Eq(id)).SetLockMode(lockMode),
            api
        );

        await Assert.That(locked.Count).IsEqualTo(1);
    }

    private static async ValueTask<System.Collections.Generic.IList<Account>> List(
        ICriteria<Account> criteria,
        SessionApi api
    ) => api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    /// <summary>
    /// Whether the row's <c>xmax</c> is the transaction of the session: asked inside it, so it is
    /// the lock this transaction just took. A row locked or referenced earlier keeps a non-zero
    /// <c>xmax</c>, so comparing with 0 would prove nothing.
    /// </summary>
    private static async Task<bool> LockedByThisTransactionAsync(
        ISession session,
        Guid id,
        SessionApi api
    )
    {
        var answer = await session
            .CreateSQLQuery(
                $"SELECT (xmax = pg_current_xact_id()::xid)::text FROM lock_accounts WHERE id = {id}"
            )
            .UniqueResult<string>(api);

        return answer == "true";
    }

    private static async Task AssertLockNotAvailable(Func<Task<int>> statement)
    {
        var refused = await Assert.That(statement).Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
    }

    private static string UniqueText(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private async Task<Guid> SeedAccountAsync(string holder)
    {
        var id = Guid.NewGuid();

        await ExecuteAsync(
            "INSERT INTO lock_accounts (id, holder, code) VALUES ($1, $2, $3)",
            id,
            holder,
            UniqueText("code")
        );

        return id;
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task SeedTicketAsync(Guid id) =>
        await ExecuteAsync("INSERT INTO lock_tickets (id, label) VALUES ($1, 'ticket')", id);

    private async Task<int> TicketVersionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT version FROM lock_tickets WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> HolderAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT holder FROM lock_accounts WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string?)await command.ExecuteScalarAsync();
    }

    /// <summary>The row's <c>xmin</c> as the database reports it, read as text so nothing depends on the driver's xid mapping.</summary>
    private async Task<uint> XminAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT xmin::text FROM lock_accounts WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return uint.Parse(
            (string)(await command.ExecuteScalarAsync())!,
            System.Globalization.CultureInfo.InvariantCulture
        );
    }
}
