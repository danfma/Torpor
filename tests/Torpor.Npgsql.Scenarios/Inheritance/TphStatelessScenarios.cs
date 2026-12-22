using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance;

/// <summary>
/// Live PostgreSQL scenarios of the stateless session over a table-per-hierarchy mapping (ADR-0034,
/// Slice 6), with and without column arrays. A suite inherits them with <c>[InheritsTests]</c>.
/// </summary>
public abstract class TphStatelessScenarios(ScenarioDatabase database)
{
    private const string SchemaDdl = """
        CREATE SCHEMA IF NOT EXISTS tph_stateless;

        CREATE TABLE IF NOT EXISTS tph_stateless.accounts (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            account_kind text NOT NULL,
            rate numeric(9, 4) NULL,
            overdraft integer NULL
        );
        """;

    private static readonly ConditionalWeakTable<ScenarioDatabase, SemaphoreSlim> SchemaGates =
        new();

    [Test]
    [MatrixDataSource]
    public async Task MixedInsertAndUpdateStoreEachRowsOwnValues(
        SessionApi api,
        [Matrix(true, false)] bool arrays
    )
    {
        await using var dataSource = await OpenAsync(arrays);
        var accounts = MixedAccounts();
        var log = new ExecutedStatementLog();

        await using var session = FactoryOf(dataSource, log).OpenStatelessSession();

        await session.InsertMultiple(api, accounts);

        await AssertStoredAsync(accounts);

        for (var index = 0; index < accounts.Length; index++)
        {
            Change(accounts[index], index);
        }

        await session.UpdateMultiple(api, accounts);

        await AssertStoredAsync(accounts);

        // One column-array statement per type when the driver binds arrays, none otherwise.
        await Assert.That(log.ColumnArrayUpdates).IsEqualTo(arrays ? 2 : 0);
    }

    // An atomic batch has no transaction around it: PostgreSQL alone undoes the first insert.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedInsertThatFailsOnItsSecondStatementStoresNothing(SessionApi api)
    {
        await using var dataSource = await OpenAsync(arrays: true);
        var checking = new CheckingAccount(Guid.NewGuid(), "duplicated", 10);
        Account[] batch = [checking, new SavingsAccount(checking.Id, "duplicated", 1m)];

        await using var session = FactoryOf(dataSource).OpenStatelessSession();

        var failure = await Assert
            .That(async () => await session.InsertMultiple(api, batch))
            .Throws<PostgresException>();

        await Assert.That(failure!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(await CountTitledAsync("duplicated", batch)).IsEqualTo(0);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AStaleMixedBatchNamesTheLowestInputRowAndWritesNothing(
        SessionApi api,
        [Matrix(true, false)] bool arrays
    )
    {
        await using var dataSource = await OpenAsync(arrays);
        var accounts = MixedAccounts();

        await using var session = FactoryOf(dataSource).OpenStatelessSession();

        await session.InsertMultiple(api, accounts);

        // Position 0 is a checking account, updated after the savings group; position 2 is in the
        // savings group, sent first.
        await ExecuteAsync(
            $"UPDATE tph_stateless.accounts SET title = 'moved' WHERE id IN ('{accounts[0].Id}', '{accounts[2].Id}')"
        );

        foreach (var account in accounts)
        {
            account.Title = "rewritten";
        }

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, accounts))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(accounts[0].Id);
        await Assert.That(await CountTitledAsync("rewritten", accounts)).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedUpdateJoinsTheCallersTransaction(SessionApi api)
    {
        await using var dataSource = await OpenAsync(arrays: true);
        var accounts = MixedAccounts();

        await using var session = FactoryOf(dataSource).OpenStatelessSession();

        await session.InsertMultiple(api, accounts);

        await using (var transaction = await session.BeginTransactionAsync())
        {
            foreach (var account in accounts)
            {
                account.Title = "uncommitted";
            }

            await session.UpdateMultiple(api, accounts);
            await transaction.RollbackAsync();
        }

        await Assert.That(await CountTitledAsync("uncommitted", accounts)).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SubtypeGetUpdateAndDeleteStayWithinTheSubtype(SessionApi api)
    {
        await using var dataSource = await OpenAsync(arrays: true);
        var savings = new SavingsAccount(Guid.NewGuid(), "rainy day", 1.5m);

        await using var session = FactoryOf(dataSource).OpenStatelessSession();

        await session.Insert(api, savings);

        var loaded = await session.Get<SavingsAccount, Guid>(api, savings.Id);

        await Assert.That(loaded!.Rate).IsEqualTo(1.5m);

        await Assert
            .That(async () => await session.Get<CheckingAccount, Guid>(api, savings.Id))
            .Throws<WrongClassException>();

        await Assert
            .That(() =>
                session
                    .CreateSQLQuery(
                        $"SELECT id, title, xmin, account_kind, rate, overdraft FROM tph_stateless.accounts WHERE id = {savings.Id}"
                    )
                    .AddEntity<CheckingAccount>()
                    .List()
            )
            .Throws<WrongClassException>();

        loaded.Rate = 2m;
        await session.Update(api, loaded);

        await AssertStoredAsync([loaded]);

        await session.Delete(api, loaded);

        await Assert.That(await session.Get<Account, Guid>(api, savings.Id)).IsNull();
    }

    private static Account[] MixedAccounts() =>
        [
            new CheckingAccount(Guid.NewGuid(), "c0", 10),
            new SavingsAccount(Guid.NewGuid(), "s1", 1m),
            new SavingsAccount(Guid.NewGuid(), "s2", 2m),
            new CheckingAccount(Guid.NewGuid(), "c3", 30),
            new SavingsAccount(Guid.NewGuid(), "s4", 4m),
        ];

    private static void Change(Account account, int index)
    {
        account.Title = $"changed {index}";

        if (account is SavingsAccount savings)
        {
            savings.Rate = index + 0.5m;
        }
        else
        {
            ((CheckingAccount)account).Overdraft = index * 100;
        }
    }

    private static SessionFactory FactoryOf(
        NpgsqlDataSource dataSource,
        ExecutedStatementLog? log = null
    ) =>
        SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>();
                catalog.AddSubclass<Account, SavingsAccount>(DiscriminatorFilter.Of("savings"));
                catalog.AddSubclass<Account, CheckingAccount>(DiscriminatorFilter.Of("checking"));
            },
            TenantIsolation.None,
            log is null ? SessionDiagnostics.None : new SessionDiagnostics { LoggerFactory = log }
        );

    private async Task<NpgsqlDataSource> OpenAsync(bool arrays)
    {
        var gate = SchemaGates.GetValue(database, static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync();

        try
        {
            await ExecuteAsync(SchemaDdl);
        }
        finally
        {
            gate.Release();
        }

        var builder = new NpgsqlSlimDataSourceBuilder(database.ConnectionString);

        return (arrays ? builder.EnableArrays() : builder).Build();
    }

    // Each entity's version and own columns are what its row holds, and no sibling column is set.
    private async Task AssertStoredAsync(IReadOnlyList<Account> accounts)
    {
        foreach (var account in accounts)
        {
            await using var command = database.DataSource.CreateCommand(
                $"SELECT title, xmin::text, rate, overdraft FROM tph_stateless.accounts WHERE id = '{account.Id}'"
            );

            await using var reader = await command.ExecuteReaderAsync();

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetString(0)).IsEqualTo(account.Title);

            await Assert
                .That(reader.GetString(1))
                .IsEqualTo(account.Version.ToString(CultureInfo.InvariantCulture));

            if (account is SavingsAccount savings)
            {
                await Assert.That(reader.GetDecimal(2)).IsEqualTo(savings.Rate);
                await Assert.That(reader.IsDBNull(3)).IsTrue();
            }
            else
            {
                await Assert.That(reader.IsDBNull(2)).IsTrue();

                await Assert
                    .That(reader.GetInt32(3))
                    .IsEqualTo(((CheckingAccount)account).Overdraft);
            }
        }
    }

    private async Task<long> CountTitledAsync(string title, IReadOnlyList<Account> accounts)
    {
        var ids = string.Join(",", accounts.Select(account => $"'{account.Id}'"));

        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM tph_stateless.accounts WHERE title = '{title}' AND id IN ({ids})"
        );

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }
}
