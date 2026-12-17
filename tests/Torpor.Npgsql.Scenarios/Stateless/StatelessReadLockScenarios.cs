using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Locking;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.Locking;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// Pessimistic locking on stateless reads against a real PostgreSQL (ADR-0033, Decisions 3 and 5):
/// <c>LockMode.Upgrade</c>, <c>LockMode.UpgradeNoWait</c>, and <c>LockMode.UpgradeNoKey</c> through
/// <c>Get</c>, <c>Refresh</c> and <c>Query</c>, <c>NOWAIT</c> failing immediately with <c>55P03</c>
/// and making the transaction rollback-only while keeping the session open after rollback,
/// <c>UpgradeNoKey</c> allowing a rival <c>FOR KEY SHARE</c> (movement insert) while blocking updates,
/// and refusal of locks without a transaction or with <c>LockMode.Force</c>. A suite inherits these
/// scenarios with <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class StatelessReadLockScenarios(ScenarioDatabase database)
{
    private const string RollbackOnly = "rollback-only";

    /// <summary>
    /// Long <c>lock_timeout</c> so only a statement that waits reaches it, proving <c>NOWAIT</c>
    /// failed immediately instead of blocking.
    /// </summary>
    private static readonly TimeSpan LongPatience = TimeSpan.FromSeconds(20);

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpgradeNoWaitThroughGetRefreshAndQueryFailsAtOnceAgainstAHeldRowAndLeavesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("held");

        await using var rival = LockRival.Open(database);
        await using var held = await rival.HoldAccountAsync(id);
        await using var patient = LockRival.Impatient(database, LongPatience);
        await using var session = Factory(patient).OpenStatelessSession();

        // 1. Get(..., LockMode.UpgradeNoWait)
        await using (var transaction = await session.Begin(api))
        {
            var refused = await Assert
                .That(async () => await session.Get<Account, Guid>(api, id, LockMode.UpgradeNoWait))
                .Throws<PostgresException>();

            await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
            await Assert.That(refused.MessageText).Contains("could not obtain lock on row");

            await Assert
                .That(async () => await Commit(transaction, api))
                .Throws<InvalidOperationException>()
                .WithMessageContaining(RollbackOnly);

            await Rollback(transaction, api);
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // 2. Refresh(..., LockMode.UpgradeNoWait) leaves the instance untouched.
        var account = new Account(id, "caller copy", UniqueText("code"));

        await using (var transaction = await session.Begin(api))
        {
            var refused = await Assert
                .That(async () => await session.Refresh(api, account, LockMode.UpgradeNoWait))
                .Throws<PostgresException>();

            await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
            await Assert.That(refused.MessageText).Contains("could not obtain lock on row");
            await Assert.That(account.Holder).IsEqualTo("caller copy");

            await Assert
                .That(async () => await Commit(transaction, api))
                .Throws<InvalidOperationException>()
                .WithMessageContaining(RollbackOnly);

            await Rollback(transaction, api);
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // 3. Query<Account>().SetLockMode(LockMode.UpgradeNoWait)
        await using (var transaction = await session.Begin(api))
        {
            var refused = await Assert
                .That(async () =>
                    await List(
                        session
                            .Query<Account>()
                            .Where(AccountColumns.Id.Eq(id))
                            .SetLockMode(LockMode.UpgradeNoWait),
                        api
                    )
                )
                .Throws<PostgresException>();

            await Assert.That(refused!.SqlState).IsEqualTo(LockRival.LockNotAvailable);
            await Assert.That(refused.MessageText).Contains("could not obtain lock on row");

            await Assert
                .That(async () => await Commit(transaction, api))
                .Throws<InvalidOperationException>()
                .WithMessageContaining(RollbackOnly);

            await Rollback(transaction, api);
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetRefreshAndQueryWithUpgradeHoldRowLocksUntilCommitAndReleaseThemAfter(
        SessionApi api
    )
    {
        var first = await SeedAccountAsync("lock-1");
        var second = await SeedAccountAsync("lock-2");
        var outside = await SeedAccountAsync("lock-3");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenStatelessSession();

        await using (var transaction = await session.Begin(api))
        {
            var loaded = await session.Get<Account, Guid>(api, first, LockMode.Upgrade);

            await Assert.That(loaded!.Holder).IsEqualTo("lock-1");
            await AssertLockNotAvailable(() => rival.RenameAsync(first, "rival"));

            var refreshed = new Account(first, "stale holder", UniqueText("code"));

            await session.Refresh(api, refreshed, LockMode.Upgrade);

            await Assert.That(refreshed.Holder).IsEqualTo("lock-1");
            await AssertLockNotAvailable(() => rival.RenameAsync(first, "rival"));

            var page = await List(
                session
                    .Query<Account>()
                    .Where(AccountColumns.Id.In(second, outside))
                    .OrderBy(AccountColumns.Holder)
                    .Take(1)
                    .SetLockMode(LockMode.Upgrade),
                api
            );

            await Assert.That(page.Select(account => account.Id).SequenceEqual([second])).IsTrue();
            await AssertLockNotAvailable(() => rival.RenameAsync(second, "rival"));
            await Assert.That(await rival.RenameAsync(outside, "rival")).IsEqualTo(1);

            await Commit(transaction, api);
        }

        await Assert.That(await rival.RenameAsync(first, "after commit 1")).IsEqualTo(1);
        await Assert.That(await rival.RenameAsync(second, "after commit 2")).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LocksWithoutATransactionAndLockModeForceAreRefusedAndLeaveTheRowFree(
        SessionApi api
    )
    {
        var id = await SeedAccountAsync("free");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenStatelessSession();

        var existing = (await session.Get<Account, Guid>(api, id))!;

        await Assert
            .That(async () => await session.Get<Account, Guid>(api, id, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert
            .That(async () => await session.Refresh(api, existing, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert
            .That(async () =>
                await List(
                    session
                        .Query<Account>()
                        .Where(AccountColumns.Id.Eq(id))
                        .SetLockMode(LockMode.Upgrade),
                    api
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert
            .That(() => session.Query<Account>().SetLockMode(LockMode.Force))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(await rival.RenameAsync(id, "rival")).IsEqualTo(1);

        await using (var transaction = await session.Begin(api))
        {
            await Assert
                .That(async () => await session.Get<Account, Guid>(api, id, LockMode.Force))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("LockMode.Force");

            await Assert
                .That(async () => await session.Refresh(api, existing, LockMode.Force))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("LockMode.Force");

            await Assert
                .That(() => session.Query<Account>().SetLockMode(LockMode.Force))
                .Throws<ArgumentOutOfRangeException>();

            await Rollback(transaction, api);
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetRefreshAndQueryWithUpgradeNoKeyBlockRivalUpdatesWhileAllowingKeyShareInserts(
        SessionApi api
    )
    {
        var first = await SeedAccountAsync("nokey-1");
        var second = await SeedAccountAsync("nokey-2");
        var third = await SeedAccountAsync("nokey-3");

        await using var rival = LockRival.Open(database);
        await using var session = Factory(database.DataSource).OpenStatelessSession();

        await using (var transaction = await session.Begin(api))
        {
            var loaded = await session.Get<Account, Guid>(api, first, LockMode.UpgradeNoKey);

            await Assert.That(loaded!.Holder).IsEqualTo("nokey-1");
            await AssertLockNotAvailable(() => rival.RenameAsync(first, "rival"));
            await Assert.That(await rival.InsertMovementAsync(first)).IsEqualTo(1);

            var refreshed = new Account(second, "stale holder", UniqueText("code"));

            await session.Refresh(api, refreshed, LockMode.UpgradeNoKey);

            await Assert.That(refreshed.Holder).IsEqualTo("nokey-2");
            await AssertLockNotAvailable(() => rival.RenameAsync(second, "rival"));
            await Assert.That(await rival.InsertMovementAsync(second)).IsEqualTo(1);

            var page = await List(
                session
                    .Query<Account>()
                    .Where(AccountColumns.Id.Eq(third))
                    .SetLockMode(LockMode.UpgradeNoKey),
                api
            );

            await Assert.That(page.Select(account => account.Id).SequenceEqual([third])).IsTrue();
            await AssertLockNotAvailable(() => rival.RenameAsync(third, "rival"));
            await Assert.That(await rival.InsertMovementAsync(third)).IsEqualTo(1);

            await Commit(transaction, api);
        }

        await Assert.That(await rival.RenameAsync(first, "after commit 1")).IsEqualTo(1);
        await Assert.That(await rival.RenameAsync(second, "after commit 2")).IsEqualTo(1);
        await Assert.That(await rival.RenameAsync(third, "after commit 3")).IsEqualTo(1);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
            catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>()
        );

    private static async ValueTask<IList<Account>> List(
        ICriteria<Account> criteria,
        SessionApi api
    ) => api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static async ValueTask Commit(ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Commit();
        }
        else
        {
            await transaction.CommitAsync();
        }
    }

    private static async ValueTask Rollback(ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Rollback();
        }
        else
        {
            await transaction.RollbackAsync();
        }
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

        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO lock_accounts (id, holder, code) VALUES ($1, $2, $3)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = holder });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = UniqueText("code") });

        await command.ExecuteNonQueryAsync();

        return id;
    }
}
