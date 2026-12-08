using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.RowVersions;

/// <summary>
/// A database-generated version, PostgreSQL's <c>xmin</c> (ADR-0015), against a real PostgreSQL:
/// two sessions racing on one row, a row touched by raw SQL between load and write, and the value
/// the entity holds after each write. The tables have no version column. A suite inherits them with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class RowVersionScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS boards (
            id uuid PRIMARY KEY, title text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS cards (
            id uuid PRIMARY KEY, title text NOT NULL, board_id uuid NOT NULL REFERENCES boards (id)
        );
        CREATE TABLE IF NOT EXISTS tenant_notes (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL, body text NOT NULL
        );
        """;

    /// <summary>The overlapping race watches the server for a blocked write, so two of them never run together.</summary>
    private const string OverlappingRaces = "row-version-overlap";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheSecondOfTwoSessionsThatLoadedTheRowFailsWithAStaleWrite(SessionApi api)
    {
        var id = await SeedBoardAsync("loaded");

        await using var first = Factory().OpenSession();
        await using var second = Factory().OpenSession();

        var winner = (await first.Get<Board, Guid>(api, id))!;
        var loser = (await second.Get<Board, Guid>(api, id))!;

        winner.Rename("winner");
        await first.Flush(api);

        loser.Rename("loser");

        await Assert
            .That(async () => await second.Flush(api))
            .Throws<StaleObjectStateException>()
            .WithMessageContaining(nameof(Board));

        await Assert.That(await TitleAsync("boards", id)).IsEqualTo("winner");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    [NotInParallel(OverlappingRaces)]
    public async Task AWriteThatWaitsOnTheWinnersRowLockFailsOnceTheWinnerCommits(SessionApi api)
    {
        var id = await SeedBoardAsync("loaded");

        await using var first = Factory().OpenSession();
        await using var second = Factory().OpenSession();

        var winner = (await first.Get<Board, Guid>(api, id))!;
        var loser = (await second.Get<Board, Guid>(api, id))!;

        var transaction = await first.Begin(api);

        winner.Rename("winner");
        await first.Flush(api);

        loser.Rename("loser");

        var blocked = Task.Run(async () => await second.Flush(api));

        await WaitForABlockedWriteAsync();
        await transaction.Commit(api);

        await Assert
            .That(async () => await blocked.WaitAsync(Patience))
            .Throws<StaleObjectStateException>();

        await Assert.That(await TitleAsync("boards", id)).IsEqualTo("winner");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowTouchedByRawSqlBetweenLoadAndWriteMakesTheUpdateStale(SessionApi api)
    {
        var id = await SeedBoardAsync("loaded");

        await using var session = Factory().OpenSession();
        var board = (await session.Get<Board, Guid>(api, id))!;

        // No mapped column changes, and the row still gets a new version.
        await ExecuteAsync("UPDATE boards SET title = title WHERE id = $1", id);

        board.Rename("mine");

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await TitleAsync("boards", id)).IsEqualTo("loaded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowTouchedByRawSqlBetweenLoadAndWriteMakesTheDeleteStale(SessionApi api)
    {
        var id = await SeedBoardAsync("loaded");

        await using var session = Factory().OpenSession();
        var board = (await session.Get<Board, Guid>(api, id))!;

        await ExecuteAsync("UPDATE boards SET title = title WHERE id = $1", id);
        session.Delete(board);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await CountAsync("boards", id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheMemberHoldsTheRowsXminAfterAnInsertAndAfterEachUpdate(SessionApi api)
    {
        var board = new Board(Guid.NewGuid(), "new");

        await using var session = Factory().OpenSession();

        session.Add(board);
        await session.Flush(api);

        await Assert.That(board.RowVersion).IsNotEqualTo(0u);
        await Assert.That(board.RowVersion).IsEqualTo(await XminAsync("boards", board.Id));

        var inserted = board.RowVersion;

        board.Rename("renamed");
        await session.Flush(api);

        await Assert.That(board.RowVersion).IsNotEqualTo(inserted);
        await Assert.That(board.RowVersion).IsEqualTo(await XminAsync("boards", board.Id));

        board.Rename("again");
        await session.Flush(api);

        await Assert.That(board.RowVersion).IsEqualTo(await XminAsync("boards", board.Id));
        await Assert.That(await TitleAsync("boards", board.Id)).IsEqualTo("again");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertAndAnUpdateInOneTransactionSucceedWithTheTransactionsVersion(
        SessionApi api
    )
    {
        var board = new Board(Guid.NewGuid(), "new");

        await using var session = Factory().OpenSession();

        var transaction = await session.Begin(api);

        session.Add(board);
        await session.Flush(api);

        var inserted = board.RowVersion;

        board.Rename("renamed");
        await session.Flush(api);
        await transaction.Commit(api);

        // Both writes carry the transaction's id.
        await Assert.That(board.RowVersion).IsEqualTo(inserted);
        await Assert.That(board.RowVersion).IsEqualTo(await XminAsync("boards", board.Id));
        await Assert.That(await TitleAsync("boards", board.Id)).IsEqualTo("renamed");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AParentAndItsChildrenInsertedInOneFlushAllReceiveTheirVersions(SessionApi api)
    {
        var board = new Board(Guid.NewGuid(), "parent");
        var cards = new[] { new Card(Guid.NewGuid(), "one"), new Card(Guid.NewGuid(), "two") };

        foreach (var card in cards)
        {
            board.Add(card);
        }

        await using var session = Factory().OpenSession();

        session.Add(board);
        await session.Flush(api);

        await Assert.That(board.RowVersion).IsEqualTo(await XminAsync("boards", board.Id));

        foreach (var card in cards)
        {
            await Assert.That(card.RowVersion).IsNotEqualTo(0u);
            await Assert.That(card.RowVersion).IsEqualTo(await XminAsync("cards", card.Id));
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOrphanChildTouchedByRawSqlMakesTheFlushStaleAndRollsItBack(SessionApi api)
    {
        var (board, cards) = await SeedBoardWithCardsAsync(api);

        await using var session = Factory().OpenSession();
        var loaded = (await session.Get<Board, Guid>(api, board.Id))!;
        var children = loaded.Cards.ToList();

        // Loading the children records the versions the writes will check.
        await Assert.That(children.Count).IsEqualTo(2);

        await ExecuteAsync("UPDATE cards SET title = title WHERE id = $1", cards[1].Id);

        loaded.Rename("renamed");
        loaded.Remove(children.Single(card => card.Id == cards[0].Id));
        loaded.Remove(children.Single(card => card.Id == cards[1].Id));

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        // The implicit transaction rolled the whole flush back: the board keeps its title.
        await Assert.That(await TitleAsync("boards", board.Id)).IsEqualTo("parent");
        await Assert.That(await CountAsync("cards", cards[0].Id)).IsEqualTo(1L);
        await Assert.That(await CountAsync("cards", cards[1].Id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACascadedDeleteWithAChildTouchedByRawSqlRollsBackAndDeletesNothing(
        SessionApi api
    )
    {
        var (board, cards) = await SeedBoardWithCardsAsync(api);

        await using var session = Factory().OpenSession();
        var loaded = (await session.Get<Board, Guid>(api, board.Id))!;

        await Assert.That(loaded.Cards.Count()).IsEqualTo(2);

        await ExecuteAsync("UPDATE cards SET title = title WHERE id = $1", cards[1].Id);
        session.Delete(loaded);

        // The stale delete of the child leaves its row in place, so the foreign key stops the
        // parent's delete in the same batch before Torpor reads any row count: PostgreSQL's error
        // surfaces, not StaleObjectStateException. Either way nothing is deleted.
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>()
            .WithMessageContaining("cards_board_id_fkey");

        await Assert.That(await CountAsync("boards", board.Id)).IsEqualTo(1L);
        await Assert.That(await CountAsync("cards", cards[0].Id)).IsEqualTo(1L);
        await Assert.That(await CountAsync("cards", cards[1].Id)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedEntityUpdatesAndAnotherTenantsDeleteIsStale(SessionApi api)
    {
        var (owner, stranger) = (Guid.NewGuid(), Guid.NewGuid());
        var note = new TenantNote(Guid.NewGuid(), "first");

        await using (var setup = TenantFactory().OpenSession(TenantIdentifier.From(owner)))
        {
            setup.Add(note);
            await setup.Flush(api);
        }

        await Assert.That(note.RowVersion).IsEqualTo(await XminAsync("tenant_notes", note.Id));

        await using (var session = TenantFactory().OpenSession(TenantIdentifier.From(owner)))
        {
            var loaded = (await session.Get<TenantNote, Guid>(api, note.Id))!;

            loaded.Rewrite("second");
            await session.Flush(api);

            await Assert
                .That(loaded.RowVersion)
                .IsEqualTo(await XminAsync("tenant_notes", note.Id));
        }

        await using (var session = TenantFactory().OpenSession(TenantIdentifier.From(stranger)))
        {
            session.Delete(new TenantNote(note.Id, "not mine"));

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<StaleObjectStateException>();
        }

        await Assert.That(await CountAsync("tenant_notes", note.Id)).IsEqualTo(1L);
        await Assert.That(await TitleAsync("tenant_notes", note.Id, "body")).IsEqualTo("second");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAfterAStaleFailureReturnsTheStaleInstanceAndANewSessionSeesTheCurrentVersion(
        SessionApi api
    )
    {
        var id = await SeedBoardAsync("loaded");

        await using var session = Factory().OpenSession();
        var board = (await session.Get<Board, Guid>(api, id))!;
        var stale = board.RowVersion;

        await ExecuteAsync("UPDATE boards SET title = 'other' WHERE id = $1", id);

        board.Rename("mine");

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await session.Get<Board, Guid>(api, id)).IsSameReferenceAs(board);
        await Assert.That(board.RowVersion).IsEqualTo(stale);

        await using var fresh = Factory().OpenSession();
        var current = (await fresh.Get<Board, Guid>(api, id))!;

        await Assert.That(current.RowVersion).IsNotEqualTo(stale);
        await Assert.That(current.RowVersion).IsEqualTo(await XminAsync("boards", id));
        await Assert.That(current.Title).IsEqualTo("other");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeSqlHydratesTheVersionWhenItIsSelectedAndExplainsWhenItIsNot(
        SessionApi api
    )
    {
        var id = await SeedBoardAsync("native");

        await using var session = Factory().OpenSession();

        var boards = await session
            .CreateSQLQuery($"SELECT t.*, t.xmin FROM boards t WHERE t.id = {id}")
            .AddEntity<Board>()
            .List(api);

        await Assert.That(boards.Single().RowVersion).IsEqualTo(await XminAsync("boards", id));

        await using var other = Factory().OpenSession();

        await Assert
            .That(async () =>
                await other
                    .CreateSQLQuery($"SELECT * FROM boards WHERE id = {id}")
                    .AddEntity<Board>()
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is the entity's generated version")
            .And.HasMessageContaining("select it explicitly");
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    /// <summary>A catalog with a tenant-scoped type needs a tenant to open a session, so it is a factory of its own.</summary>
    private SessionFactory TenantFactory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
            catalog.Add<TenantNotePersistence, TenantNote, Guid, TenantNoteSnapshot>()
        );

    private async Task<(Board Board, Card[] Cards)> SeedBoardWithCardsAsync(SessionApi api)
    {
        var board = new Board(Guid.NewGuid(), "parent");
        var cards = new[] { new Card(Guid.NewGuid(), "one"), new Card(Guid.NewGuid(), "two") };

        foreach (var card in cards)
        {
            board.Add(card);
        }

        await using var session = Factory().OpenSession();

        session.Add(board);
        await session.Flush(api);

        return (board, cards);
    }

    private async Task<Guid> SeedBoardAsync(string title)
    {
        var id = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO boards VALUES ($1, $2)", id, title);

        return id;
    }

    /// <summary>
    /// Waits until the server has a write on <c>boards</c> waiting for a row lock. Only this race holds
    /// a lock on a board across statements, and its two variants never run together, so no other
    /// scenario can have such a write waiting.
    /// </summary>
    private async Task WaitForABlockedWriteAsync()
    {
        using var timeout = new System.Threading.CancellationTokenSource(Patience);

        while (true)
        {
            await using var command = database.DataSource.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE 'UPDATE \"boards\"%'"
            );

            if ((long)(await command.ExecuteScalarAsync(timeout.Token))! > 0)
            {
                return;
            }

            await Task.Delay(25, timeout.Token);
        }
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

    private async Task<long> CountAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> TitleAsync(string table, Guid id, string column = "title")
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT {column} FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (string?)await command.ExecuteScalarAsync();
    }

    /// <summary>The row's <c>xmin</c> as the database reports it, read as text so nothing depends on the driver's xid mapping.</summary>
    private async Task<uint> XminAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT xmin::text FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return uint.Parse(
            (string)(await command.ExecuteScalarAsync())!,
            System.Globalization.CultureInfo.InvariantCulture
        );
    }
}
