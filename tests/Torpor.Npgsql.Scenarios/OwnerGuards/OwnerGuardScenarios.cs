using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>
/// The owner guard of ADR-0024 against a real PostgreSQL: a membership change of a loaded, versioned
/// owner increments and checks its version first, alone, so two transactions that add children of
/// the same root conflict as a stale write instead of deadlocking on the children's unique index. A
/// suite inherits them with <c>[InheritsTests]</c> and supplies the database, so they run under JIT
/// and Native AOT. Every race runs with the provider's default batching and with none.
/// </summary>
public abstract class OwnerGuardScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS rosters (
            id uuid PRIMARY KEY, title text NOT NULL, stamp text NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS roster_staff (
            id uuid PRIMARY KEY, person int NOT NULL,
            roster_id uuid NOT NULL REFERENCES rosters (id),
            UNIQUE (roster_id, person)
        );
        CREATE TABLE IF NOT EXISTS tallies (
            id uuid PRIMARY KEY, title text NOT NULL, stamp text NOT NULL DEFAULT '',
            version int NOT NULL
        );
        CREATE TABLE IF NOT EXISTS tally_entries (
            id uuid PRIMARY KEY, person int NOT NULL,
            tally_id uuid NOT NULL REFERENCES tallies (id),
            UNIQUE (tally_id, person)
        );
        CREATE TABLE IF NOT EXISTS tally_audit (
            id uuid PRIMARY KEY, note text NOT NULL,
            tally_id uuid NOT NULL REFERENCES tallies (id)
        );
        CREATE TABLE IF NOT EXISTS zones (
            id uuid PRIMARY KEY, name text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS lockers (
            id uuid PRIMARY KEY, label text NOT NULL,
            zone_id uuid NULL REFERENCES zones (id)
        );
        """;

    /// <summary>The races watch the server for a blocked write, so two of them never run together.</summary>
    private const string Races = "owner-guard-races";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A sequential race, not the interleaving of the reported deadlock (P5): the first session
    /// flushes both children in an open transaction, then the second adds the same persons in the
    /// opposite order. Before ADR-0024 the second wrote its children and failed with <c>23505</c>; now
    /// its guard waits for the first's row lock and it is stale before sending a child. Both batching
    /// settings are covered.
    /// </summary>
    [Test]
    [NotInParallel(Races)]
    [Arguments(SessionApi.Sync, WriteBatching.Atomic)]
    [Arguments(SessionApi.Async, WriteBatching.Atomic)]
    [Arguments(SessionApi.Sync, WriteBatching.None)]
    [Arguments(SessionApi.Async, WriteBatching.None)]
    public async Task ASecondWriterAddingTheSameChildrenInTheOppositeOrderWaitsForTheFirstAndIsStale(
        SessionApi api,
        WriteBatching batching
    )
    {
        var id = await SeedRosterAsync();

        await using var first = Factory(batching).OpenSession();
        await using var second = Factory(batching).OpenSession();

        var winner = (await first.Get<Roster, Guid>(api, id))!;
        var loser = (await second.Get<Roster, Guid>(api, id))!;
        var transaction = await first.Begin(api);

        winner.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        winner.Staff.Add(new RosterPerson(Guid.NewGuid(), 2));
        await first.Flush(api);

        loser.Staff.Add(new RosterPerson(Guid.NewGuid(), 2));
        loser.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));

        var blocked = Task.Run(async () => await second.Flush(api));

        await WaitForABlockedWriteAsync("rosters");
        await transaction.Commit(api);

        // Never 40P01, never 23505: the loser is stale before it sends a child.
        var failure = await Assert
            .That(async () => await blocked.WaitAsync(Patience))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Roster));
        await Assert.That(await CountAsync("roster_staff", "roster_id", id)).IsEqualTo(2L);
    }

    [Test]
    [NotInParallel(Races)]
    [Arguments(SessionApi.Sync, WriteBatching.Atomic)]
    [Arguments(SessionApi.Async, WriteBatching.Atomic)]
    [Arguments(SessionApi.Sync, WriteBatching.None)]
    [Arguments(SessionApi.Async, WriteBatching.None)]
    public async Task TheSameRaceWithTheRootsColumnChangedInBothSessionsForACounterRoot(
        SessionApi api,
        WriteBatching batching
    )
    {
        var id = await SeedTallyAsync();

        await using var first = Factory(batching).OpenSession();
        await using var second = Factory(batching).OpenSession();

        var winner = (await first.Get<Tally, Guid>(api, id))!;
        var loser = (await second.Get<Tally, Guid>(api, id))!;
        var transaction = await first.Begin(api);

        winner.Entries.Add(new TallyEntry(Guid.NewGuid(), 1));
        winner.Entries.Add(new TallyEntry(Guid.NewGuid(), 2));
        winner.Touch("first");
        await first.Flush(api);

        loser.Entries.Add(new TallyEntry(Guid.NewGuid(), 2));
        loser.Entries.Add(new TallyEntry(Guid.NewGuid(), 1));
        loser.Touch("second");

        var blocked = Task.Run(async () => await second.Flush(api));

        await WaitForABlockedWriteAsync("tallies");
        await transaction.Commit(api);

        await Assert
            .That(async () => await blocked.WaitAsync(Patience))
            .Throws<StaleObjectStateException>();

        await Assert.That(await CountAsync("tally_entries", "tally_id", id)).IsEqualTo(2L);
        await Assert.That(await VersionAsync(id)).IsEqualTo(1);
        await Assert.That(winner.Version).IsEqualTo(1);
    }

    [Test]
    [NotInParallel(Races)]
    [Arguments(SessionApi.Sync, WriteBatching.Atomic)]
    [Arguments(SessionApi.Async, WriteBatching.Atomic)]
    [Arguments(SessionApi.Sync, WriteBatching.None)]
    [Arguments(SessionApi.Async, WriteBatching.None)]
    public async Task TheSameRaceOverAnInverseCollection(SessionApi api, WriteBatching batching)
    {
        var id = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO boards VALUES ($1, 'shared')", id);

        await using var first = Factory(batching).OpenSession();
        await using var second = Factory(batching).OpenSession();

        var winner = (await first.Get<Board, Guid>(api, id))!;
        var loser = (await second.Get<Board, Guid>(api, id))!;
        var transaction = await first.Begin(api);

        winner.Add(new Card(Guid.NewGuid(), "first"));
        await first.Flush(api);

        loser.Add(new Card(Guid.NewGuid(), "second"));

        var blocked = Task.Run(async () => await second.Flush(api));

        await WaitForABlockedWriteAsync("boards");
        await transaction.Commit(api);

        await Assert
            .That(async () => await blocked.WaitAsync(Patience))
            .Throws<StaleObjectStateException>();

        await Assert.That(await CountAsync("cards", "board_id", id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingAChildMovesTheRootsXminAndTheCounterAndALaterWriterThatLoadedBeforeIsStale(
        SessionApi api
    )
    {
        var roster = await SeedRosterAsync();
        var tally = await SeedTallyAsync();

        await using var stale = Factory().OpenSession();
        await using var staleTally = Factory().OpenSession();
        var late = (await stale.Get<Roster, Guid>(api, roster))!;
        var lateTally = (await staleTally.Get<Tally, Guid>(api, tally))!;

        var before = await XminAsync("rosters", roster);

        await using (var session = Factory().OpenSession())
        {
            var loaded = (await session.Get<Roster, Guid>(api, roster))!;
            var tallied = (await session.Get<Tally, Guid>(api, tally))!;

            loaded.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
            tallied.Entries.Add(new TallyEntry(Guid.NewGuid(), 1));
            await session.Flush(api);

            await Assert.That(loaded.RowVersion).IsEqualTo(await XminAsync("rosters", roster));
            await Assert.That(tallied.Version).IsEqualTo(1);
        }

        await Assert.That(await XminAsync("rosters", roster)).IsNotEqualTo(before);
        await Assert.That(await VersionAsync(tally)).IsEqualTo(1);

        late.Staff.Add(new RosterPerson(Guid.NewGuid(), 2));
        lateTally.Entries.Add(new TallyEntry(Guid.NewGuid(), 2));

        await Assert.That(async () => await stale.Flush(api)).Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await staleTally.Flush(api))
            .Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyMappedAsAPlainFieldMayPointAtARowInsertedInTheSameFlushAsAGuard(
        SessionApi api
    )
    {
        var roster = await SeedRosterAsync();
        var locker = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO lockers (id, label) VALUES ($1, 'old')", locker);

        await using var session = Factory().OpenSession();
        var loadedRoster = (await session.Get<Roster, Guid>(api, roster))!;
        var loadedLocker = (await session.Get<Locker, Guid>(api, locker))!;
        var zone = new Zone(Guid.NewGuid(), "new");

        loadedRoster.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        loadedLocker.MoveTo(zone);
        session.Add(zone);

        // No 23503: the guard is sent first but references nothing, and the locker's update still
        // follows every insert.
        await session.Flush(api);

        await Assert.That(await CountAsync("roster_staff", "roster_id", roster)).IsEqualTo(1L);
        await Assert.That(await ZoneOfAsync(locker)).IsEqualTo(zone.Id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheGuardTakesNoKeyLockSoAnotherConnectionStillInsertsAReferencingRow(
        SessionApi api
    )
    {
        var id = await SeedRosterAsync();

        await using var session = Factory().OpenSession();
        var before = await XminAsync("rosters", id);
        var roster = (await session.Get<Roster, Guid>(api, id))!;
        var transaction = await session.Begin(api);

        roster.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        await session.Flush(api);

        await using (var other = await database.DataSource.OpenConnectionAsync())
        {
            await using var timeout = other.CreateCommand();

            timeout.CommandText = "SET lock_timeout = '1s'";
            await timeout.ExecuteNonQueryAsync();

            await using var insert = other.CreateCommand();

            insert.CommandText =
                "INSERT INTO roster_staff (id, person, roster_id) VALUES ($1, 99, $2)";
            insert.Parameters.Add(new NpgsqlParameter { Value = Guid.NewGuid() });
            insert.Parameters.Add(new NpgsqlParameter { Value = id });

            await insert.ExecuteNonQueryAsync();
        }

        await transaction.Commit(api);

        // The guard was sent: the root's row moved although none of its columns changed.
        await Assert.That(await XminAsync("rosters", id)).IsNotEqualTo(before);
        await Assert.That(await CountAsync("roster_staff", "roster_id", id)).IsEqualTo(2L);
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task ARootLockedByTheSameTransactionIsGuardedUnderItsOwnLock(
        SessionApi api,
        LockMode mode
    )
    {
        var id = await SeedRosterAsync();
        var before = await XminAsync("rosters", id);

        await using var session = Factory().OpenSession();
        var transaction = await session.Begin(api);
        var roster = (await session.Get<Roster, Guid>(api, id, mode))!;

        roster.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(await XminAsync("rosters", id)).IsNotEqualTo(before);
        await Assert.That(await CountAsync("roster_staff", "roster_id", id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderRepeatableReadTheSecondWriterFailsWithASerializationFailureAndWritesNoChild(
        SessionApi api
    )
    {
        var id = await SeedRosterAsync();

        await using var firstConnection = await OpenAsync(api);
        await using var secondConnection = await OpenAsync(api);
        var firstTransaction = await firstConnection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead
        );

        var secondTransaction = await secondConnection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead
        );

        await using var first = Supplied(firstConnection, firstTransaction);
        await using var second = Supplied(secondConnection, secondTransaction);

        var winner = (await first.Get<Roster, Guid>(api, id))!;
        var loser = (await second.Get<Roster, Guid>(api, id))!;

        winner.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        await first.Flush(api);
        await firstTransaction.CommitAsync();

        loser.Staff.Add(new RosterPerson(Guid.NewGuid(), 2));

        var failure = await Assert
            .That(async () => await second.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(failure!.SqlState).IsEqualTo("40001");
        await Assert.That(second.State).IsEqualTo(SessionState.Faulted);
        await Assert.That(await CountAsync("roster_staff", "roster_id", id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoFlushesInOneTransactionGuardTwiceAndTheSessionsXminMatchesTheRow(
        SessionApi api
    )
    {
        var id = await SeedRosterAsync();

        await using var session = Factory().OpenSession();
        var roster = (await session.Get<Roster, Guid>(api, id))!;
        var transaction = await session.Begin(api);

        roster.Staff.Add(new RosterPerson(Guid.NewGuid(), 1));
        await session.Flush(api);
        roster.Staff.Add(new RosterPerson(Guid.NewGuid(), 2));
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(roster.RowVersion).IsEqualTo(await XminAsync("rosters", id));
        await Assert.That(await CountAsync("roster_staff", "roster_id", id)).IsEqualTo(2L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACollectionThatOptsOutLeavesTheRootsVersionAlone(SessionApi api)
    {
        var id = await SeedTallyAsync();

        await using var session = Factory().OpenSession();
        var tally = (await session.Get<Tally, Guid>(api, id))!;

        tally.Audit.Add(new TallyAudit(Guid.NewGuid(), "looked"));
        await session.Flush(api);

        await Assert.That(await CountAsync("tally_audit", "tally_id", id)).IsEqualTo(1L);
        await Assert.That(await VersionAsync(id)).IsEqualTo(0);
        await Assert.That(tally.Version).IsEqualTo(0);
    }

    private SessionFactory Factory(WriteBatching? batching = null)
    {
        var provider = NpgsqlProvider.Create(database.DataSource);

        return SessionFactory.Create(
            batching is { } chosen ? provider with { WriteBatching = chosen } : provider,
            Register
        );
    }

    private SessionFactory SuppliedFactory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), Register);

    private ISession Supplied(NpgsqlConnection connection, System.Data.Common.DbTransaction tx) =>
        SuppliedFactory().WithOptions().Connection(connection).Transaction(tx).OpenSession();

    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<RosterPersistence, Roster, Guid, RosterSnapshot>();
        catalog.Add<RosterPersonPersistence, RosterPerson, Guid, RosterPersonSnapshot>();
        catalog.Add<TallyPersistence, Tally, Guid, TallySnapshot>();
        catalog.Add<TallyEntryPersistence, TallyEntry, Guid, TallyEntrySnapshot>();
        catalog.Add<TallyAuditPersistence, TallyAudit, Guid, TallyAuditSnapshot>();
        catalog.Add<ZonePersistence, Zone, Guid, ZoneSnapshot>();
        catalog.Add<LockerPersistence, Locker, Guid, LockerSnapshot>();
        catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
        catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
    }

    private async Task<NpgsqlConnection> OpenAsync(SessionApi api) =>
        api == SessionApi.Sync
            ? database.DataSource.OpenConnection()
            : await database.DataSource.OpenConnectionAsync();

    private async Task<Guid> SeedRosterAsync()
    {
        var id = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO rosters (id, title) VALUES ($1, 'seeded')", id);

        return id;
    }

    private async Task<Guid> SeedTallyAsync()
    {
        var id = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO tallies (id, title, version) VALUES ($1, 'seeded', 0)", id);

        return id;
    }

    /// <summary>
    /// Waits until the server has a write on <paramref name="table"/> waiting for a row lock. Only
    /// the races hold a lock on such a row across statements, and they never run together.
    /// </summary>
    private async Task WaitForABlockedWriteAsync(string table)
    {
        using var timeout = new CancellationTokenSource(Patience);

        while (true)
        {
            await using var command = database.DataSource.CreateCommand(
                $"SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE 'UPDATE \"{table}\"%'"
            );

            if ((long)(await command.ExecuteScalarAsync(timeout.Token))! > 0)
            {
                return;
            }

            await Task.Delay(25, timeout.Token);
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

    private async Task<long> CountAsync(string table, string key, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE {key} = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<int> VersionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT version FROM tallies WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<Guid?> ZoneOfAsync(Guid locker)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT zone_id FROM lockers WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = locker });

        return (Guid?)await command.ExecuteScalarAsync();
    }

    /// <summary>The row's <c>xmin</c> as the database reports it, read as text so nothing depends on the driver's xid mapping.</summary>
    private async Task<uint> XminAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT xmin::text FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return uint.Parse(
            (string)(await command.ExecuteScalarAsync())!,
            CultureInfo.InvariantCulture
        );
    }
}
