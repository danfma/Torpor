using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Npgsql.Scenarios.SuppliedConnection;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// The transactions of a stateless session (ADR-0033, Decision 3) against a real PostgreSQL: a
/// session over the connection and the transaction the application supplies (ADR-0018), which only
/// the application commits or rolls back, and the session's own transaction, rolled back. The rows
/// are checked from outside the transaction with plain SQL, and after the end of it by reading them
/// again through an <see cref="ISession"/>. The tables are those of the row-version scenarios. A
/// suite inherits them with <c>[InheritsTests]</c> and supplies the database, so they run under JIT
/// and Native AOT.
/// </summary>
public abstract class StatelessTransactionScenarios(ScenarioDatabase database)
{
    private const int Rows = 3;
    private const int ChunkSize = 3;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportOverTheApplicationsTransactionIsInvisibleUntilTheApplicationCommits(
        SessionApi api
    )
    {
        var boards = NewBoards();
        var cards = NewCards(boards);
        var outbox = new Board(Guid.NewGuid(), "written by the application");

        await using var connection = await OpenConnection(api);
        await using var transaction = await connection.BeginAsApplication(api);

        await using (var session = Supplied(connection, transaction))
        {
            await session.InsertMultiple(api, boards);
            await session.InsertMultiple(api, cards);

            // The application's own SQL joins the transaction after the session's statements.
            await InsertBoardAsApplication(connection, transaction, outbox, api);

            await session.UpdateMultiple(api, RetitleAll(boards));

            await Assert.That(session.State).IsEqualTo(SessionState.Open);
        }

        // The session never ended what it did not begin: the connection is open, the transaction is
        // still the application's, and the rows are visible in it and nowhere else.
        await Assert.That(connection.State).IsEqualTo(ConnectionState.Open);
        await Assert
            .That(await CountInTransactionAsync(connection, transaction, "boards", boards, api))
            .IsEqualTo(Rows);
        await Assert
            .That(await CountInTransactionAsync(connection, transaction, "cards", cards, api))
            .IsEqualTo(Rows * 2);
        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(0L);
        await Assert.That(await CountAsync("cards", cards)).IsEqualTo(0L);
        await Assert.That(await CountAsync("boards", [outbox])).IsEqualTo(0L);

        await transaction.CommitAsApplication(api);

        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(Rows);
        await Assert.That(await CountAsync("cards", cards)).IsEqualTo(Rows * 2L);
        await Assert.That(await CountAsync("boards", [outbox])).IsEqualTo(1L);

        // A tracked session reads back what the stateless one wrote, at the version it returned.
        await using var reader = Factory().OpenSession();

        foreach (var board in boards)
        {
            var read = await reader.Get<Board, Guid>(api, board.Id);

            await Assert.That(read).IsNotNull();
            await Assert.That(read!.Title).IsEqualTo(board.Title);
            await Assert.That(read.RowVersion).IsEqualTo(board.RowVersion);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WhenTheApplicationRollsBackNothingRemainsAndTheRowsCanBeWrittenAgain(
        SessionApi api
    )
    {
        var boards = NewBoards();
        var cards = NewCards(boards);

        await using var connection = await OpenConnection(api);
        var transaction = await connection.BeginAsApplication(api);

        await using (var session = Supplied(connection, transaction))
        {
            await session.InsertMultiple(api, boards);
            await session.InsertMultiple(api, cards);

            await Assert.That(await CountAsync("boards", boards)).IsEqualTo(0L);
        }

        await transaction.RollbackAsApplication(api);
        await transaction.DisposeAsync();

        await Assert.That(connection.State).IsEqualTo(ConnectionState.Open);
        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(0L);
        await Assert.That(await CountAsync("cards", cards)).IsEqualTo(0L);

        await using (var reader = Factory().OpenSession())
        {
            foreach (var board in boards)
            {
                await Assert.That(await reader.Get<Board, Guid>(api, board.Id)).IsNull();
            }
        }

        // A rollback does not undo what the session did to the instances, and the job knows it: it
        // writes them again, with a session of its own, and reads the rows back.
        await using (var again = Factory().OpenStatelessSession())
        {
            await again.InsertMultiple(api, boards);
            await again.InsertMultiple(api, cards);
        }

        await using var verifier = Factory().OpenSession();

        foreach (var board in boards)
        {
            var read = await verifier.Get<Board, Guid>(api, board.Id);

            await Assert.That(read).IsNotNull();
            await Assert.That(read!.RowVersion).IsEqualTo(board.RowVersion);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleCallOverTheApplicationsTransactionFaultsTheSessionAndTheApplicationUndoesTheRest(
        SessionApi api
    )
    {
        var boards = NewBoards();

        await using (var seeding = Factory().OpenStatelessSession())
        {
            await seeding.InsertMultiple(api, boards);
        }

        // Another session changes the middle row, so the instance the job holds is outdated.
        await using (var other = Factory().OpenSession())
        {
            var current = (await other.Get<Board, Guid>(api, boards[1].Id))!;

            current.Rename("changed by another session");
            await other.Flush(api);
        }

        var versions = boards.Select(board => board.RowVersion).ToArray();

        await using var connection = await OpenConnection(api);
        var transaction = await connection.BeginAsApplication(api);
        var session = Supplied(connection, transaction);

        await using (session)
        {
            await Assert
                .That(async () => await session.UpdateMultiple(api, RetitleAll(boards)))
                .Throws<StaleObjectStateException>();

            // The transaction is the application's, so the session cannot tell whether it can go on.
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            await Assert
                .That(async () => await session.Insert(api, new Board(Guid.NewGuid(), "late")))
                .Throws<InvalidOperationException>();
        }

        await transaction.RollbackAsApplication(api);
        await transaction.DisposeAsync();

        await Assert.That(await TitleAsync(boards[0].Id)).IsEqualTo("board 0");
        await Assert.That(await TitleAsync(boards[1].Id)).IsEqualTo("changed by another session");
        await Assert.That(await TitleAsync(boards[2].Id)).IsEqualTo("board 2");
        await Assert
            .That(boards.Select(board => board.RowVersion).SequenceEqual(versions))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARollbackOfTheSessionsOwnTransactionLeavesNoRowAndTheSessionOpen(
        SessionApi api
    )
    {
        var boards = NewBoards();

        await using var session = Factory().OpenStatelessSession();

        var rolledBack = await session.Begin(api);

        await session.InsertMultiple(api, boards);
        await session.UpdateMultiple(api, RetitleAll(boards));

        // Nothing leaves the transaction before its commit.
        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(0L);

        await rolledBack.Rollback(api);

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(0L);

        await using (var reader = Factory().OpenSession())
        {
            foreach (var board in boards)
            {
                await Assert.That(await reader.Get<Board, Guid>(api, board.Id)).IsNull();
            }
        }

        // The same session writes again, and this time commits.
        var committed = await session.Begin(api);

        await session.InsertMultiple(api, boards);
        await committed.Commit(api);

        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(Rows);

        await using var verifier = Factory().OpenSession();

        foreach (var board in boards)
        {
            var read = await verifier.Get<Board, Guid>(api, board.Id);

            await Assert.That(read).IsNotNull();
            await Assert.That(read!.RowVersion).IsEqualTo(board.RowVersion);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALargeImportSplitIntoChunksInOneTransactionIsOneUnitThatCommitsOrIsUndone(
        SessionApi api
    )
    {
        // Seven boards in chunks of three: two full calls and a partial one.
        var boards = NewBoards(7);
        var existing = new Board(Guid.NewGuid(), "existing");

        await using var session = Factory().OpenStatelessSession();

        await session.Insert(api, existing);

        var import = await session.Begin(api);

        foreach (var chunk in boards.Chunk(ChunkSize))
        {
            await session.InsertMultiple(api, chunk);
        }

        await import.Commit(api);

        await Assert.That(await CountAsync("boards", boards)).IsEqualTo(7L);

        // The last chunk repeats a key: it fails, and the chunks before it are undone with it.
        var failing = NewBoards(7);

        failing[^1] = new Board(existing.Id, "duplicate key");

        var undone = await session.Begin(api);

        await Assert
            .That(async () =>
            {
                foreach (var chunk in failing.Chunk(ChunkSize))
                {
                    await session.InsertMultiple(api, chunk);
                }
            })
            .Throws<PostgresException>();

        await undone.Rollback(api);

        await Assert.That(await CountAsync("boards", failing.Take(6))).IsEqualTo(0L);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    private static List<Board> NewBoards(int count = Rows) =>
        Enumerable
            .Range(0, count)
            .Select(index => new Board(Guid.NewGuid(), $"board {index}"))
            .ToList();

    private static List<Card> NewCards(IEnumerable<Board> boards) =>
        boards
            .SelectMany(board =>
                Enumerable
                    .Range(0, 2)
                    .Select(index =>
                    {
                        var card = new Card(Guid.NewGuid(), $"{board.Title} card {index}");

                        card.PlaceOn(board);

                        return card;
                    })
            )
            .ToList();

    private static List<Board> RetitleAll(List<Board> boards)
    {
        foreach (var board in boards)
        {
            board.Rename($"{board.Title} renamed");
        }

        return boards;
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private IStatelessSession Supplied(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    ) =>
        Factory()
            .WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenStatelessSession();

    private async Task<NpgsqlConnection> OpenConnection(SessionApi api) =>
        api == SessionApi.Sync
            ? database.DataSource.OpenConnection()
            : await database.DataSource.OpenConnectionAsync();

    private static async Task InsertBoardAsApplication(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Board board,
        SessionApi api
    )
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO boards (id, title) VALUES ($1, $2)",
            connection,
            transaction
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = board.Id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = board.Title });

        if (api == SessionApi.Sync)
        {
            command.ExecuteNonQuery();

            return;
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Counts the rows with these identifiers as the application's transaction sees them.</summary>
    private static async Task<long> CountInTransactionAsync<TEntity>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        IEnumerable<TEntity> entities,
        SessionApi api
    )
        where TEntity : class
    {
        var count = 0L;

        foreach (var id in entities.Select(IdOf))
        {
            await using var command = new NpgsqlCommand(
                $"SELECT count(*) FROM {table} WHERE id = $1",
                connection,
                transaction
            );

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

            count += (long)
                (
                    api == SessionApi.Sync
                        ? command.ExecuteScalar()
                        : await command.ExecuteScalarAsync()
                )!;
        }

        return count;
    }

    private static Guid IdOf<TEntity>(TEntity entity) =>
        entity switch
        {
            Board board => board.Id,
            Card card => card.Id,
            _ => throw new ArgumentOutOfRangeException(nameof(entity), entity, "Unknown entity."),
        };

    /// <summary>Counts, from outside every transaction, the rows with these identifiers.</summary>
    private async Task<long> CountAsync<TEntity>(string table, IEnumerable<TEntity> entities)
        where TEntity : class
    {
        var count = 0L;

        foreach (var id in entities.Select(IdOf))
        {
            await using var command = database.DataSource.CreateCommand(
                $"SELECT count(*) FROM {table} WHERE id = $1"
            );

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
            count += (long)(await command.ExecuteScalarAsync())!;
        }

        return count;
    }

    private async Task<string?> TitleAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT title FROM boards WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync() as string;
    }
}
