using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// The multiple writes of a stateless session (ADR-0033, Decision 4) against a real PostgreSQL: an
/// import of parents and then children in one batch each, with the <c>xmin</c> every row got stored
/// on its own entity, and an update with a stale row in the middle, which undoes the rest. The tables
/// are those of the row-version scenarios. A suite inherits them with <c>[InheritsTests]</c> and
/// supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class StatelessMultipleWriteScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportOfParentsThenChildrenInsertsEveryRowAndStoresItsOwnXmin(
        SessionApi api
    )
    {
        var boards = Enumerable
            .Range(0, 3)
            .Select(index => new Board(Guid.NewGuid(), $"board {index}"))
            .ToList();

        var cards = boards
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

        await using var session = Factory().OpenStatelessSession();

        // The foreign key makes the order the job's: parents, then the children that name them.
        await InsertMultiple(session, api, boards);
        await InsertMultiple(session, api, cards);

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(3);
        await Assert.That(await CountAsync("cards", cards.Select(card => card.Id))).IsEqualTo(6);

        foreach (var board in boards)
        {
            await Assert.That(board.RowVersion).IsNotEqualTo(0u);
            await Assert.That(await XminAsync("boards", board.Id)).IsEqualTo(board.RowVersion);
        }

        foreach (var card in cards)
        {
            await Assert.That(card.RowVersion).IsNotEqualTo(0u);
            await Assert.That(await XminAsync("cards", card.Id)).IsEqualTo(card.RowVersion);
            await Assert.That(await BoardOfAsync(card.Id)).IsEqualTo(card.Board.Id);
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertWhoseLastRowFailsInsertsNoneOfThem(SessionApi api)
    {
        var existing = new Board(Guid.NewGuid(), "existing");
        var boards = new List<Board>
        {
            new(Guid.NewGuid(), "first"),
            new(Guid.NewGuid(), "second"),
            new(existing.Id, "duplicate key"),
        };

        await using var session = Factory().OpenStatelessSession();

        await session.InsertAsync(existing);

        await Assert
            .That(async () => await InsertMultiple(session, api, boards))
            .Throws<PostgresException>();

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(1);
        await Assert.That(boards.Take(2).All(board => board.RowVersion == 0)).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateWithAStaleRowInTheMiddleUndoesTheOthersAndChangesNoInstance(
        SessionApi api
    )
    {
        var boards = Enumerable
            .Range(0, 3)
            .Select(index => new Board(Guid.NewGuid(), $"board {index}"))
            .ToList();

        await using var writer = Factory().OpenStatelessSession();

        await InsertMultiple(writer, api, boards);

        var versions = boards.Select(board => board.RowVersion).ToArray();

        // Another session changes the middle row, so the instance of the writer is outdated.
        await using (var reader = Factory().OpenSession())
        {
            var current = (await reader.Get<Board, Guid>(api, boards[1].Id))!;

            current.Rename("changed by another session");
            await reader.Flush(api);
        }

        foreach (var board in boards)
        {
            board.Rename($"{board.Title} renamed");
        }

        var failure = await Capture(async () => await UpdateMultiple(writer, api, boards));

        // The row that was stale is the second, and it is the one the exception names.
        await Assert.That(failure).IsTypeOf<StaleObjectStateException>();
        await Assert.That(failure!.Message).Contains(nameof(Board));
        await Assert.That(((StaleObjectStateException)failure).Identifier).IsEqualTo(boards[1].Id);

        // The first and the last were updated by the batch and rolled back with the stale one.
        await Assert.That(await TitleAsync(boards[0].Id)).IsEqualTo("board 0");
        await Assert.That(await TitleAsync(boards[1].Id)).IsEqualTo("changed by another session");
        await Assert.That(await TitleAsync(boards[2].Id)).IsEqualTo("board 2");
        await Assert
            .That(boards.Select(board => board.RowVersion).SequenceEqual(versions))
            .IsTrue();
        await Assert.That(writer.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateOfEveryRowStoresEachNewXminAndADeleteRemovesThemAll(SessionApi api)
    {
        var boards = Enumerable
            .Range(0, 3)
            .Select(index => new Board(Guid.NewGuid(), $"board {index}"))
            .ToList();

        await using var session = Factory().OpenStatelessSession();

        await InsertMultiple(session, api, boards);

        var inserted = boards.Select(board => board.RowVersion).ToArray();

        foreach (var board in boards)
        {
            board.Rename($"{board.Title} again");
        }

        await UpdateMultiple(session, api, boards);

        for (var index = 0; index < boards.Count; index++)
        {
            await Assert.That(boards[index].RowVersion).IsNotEqualTo(inserted[index]);
            await Assert.That(await TitleAsync(boards[index].Id)).IsEqualTo($"board {index} again");
            await Assert
                .That(await XminAsync("boards", boards[index].Id))
                .IsEqualTo(boards[index].RowVersion);
        }

        await DeleteMultiple(session, api, boards);

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheSameInstanceTwiceIsNotDetectedAndTheDatabaseUndoesTheCall(SessionApi api)
    {
        var board = new Board(Guid.NewGuid(), "twice");
        var other = new Board(Guid.NewGuid(), "other");

        await using var session = Factory().OpenStatelessSession();

        // Two inserts of one row fail on its key, and the whole call is undone.
        await Assert
            .That(async () =>
                await InsertMultiple(session, api, new List<Board> { other, board, board })
            )
            .Throws<PostgresException>();

        await Assert.That(await CountAsync("boards", [board.Id, other.Id])).IsEqualTo(0);
        await Assert.That(board.RowVersion).IsEqualTo(0u);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // Two updates of one versioned row: the second finds the row at the version the first set.
        await InsertMultiple(session, api, new List<Board> { board, other });

        var version = board.RowVersion;

        board.Rename("renamed twice");

        await Assert
            .That(async () => await UpdateMultiple(session, api, new List<Board> { board, board }))
            .Throws<StaleObjectStateException>();

        await Assert.That(await TitleAsync(board.Id)).IsEqualTo("twice");
        await Assert.That(board.RowVersion).IsEqualTo(version);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteMultipleInsideATransactionJoinsItAndIsUndoneByItsRollback(
        SessionApi api
    )
    {
        var boards = Enumerable
            .Range(0, 3)
            .Select(index => new Board(Guid.NewGuid(), $"board {index}"))
            .ToList();

        await using var session = Factory().OpenStatelessSession();

        await InsertMultiple(session, api, boards);

        // A rolled back delete leaves every row, and the session open.
        var rolledBack = await Begin(session, api);

        await DeleteMultiple(session, api, boards);
        await Rollback(rolledBack, api);

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(3);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // A committed one removes them all, and nothing is visible before the commit.
        var committed = await Begin(session, api);

        await DeleteMultiple(session, api, boards);

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(3);

        await Commit(committed, api);

        await Assert
            .That(await CountAsync("boards", boards.Select(board => board.Id)))
            .IsEqualTo(0);
    }

    private static async ValueTask<Exception?> Capture(Func<ValueTask> call)
    {
        try
        {
            await call();

            return null;
        }
        catch (Exception failure)
        {
            return failure;
        }
    }

    private static async ValueTask<ISessionTransaction> Begin(
        IStatelessSession session,
        SessionApi api
    ) =>
        api == SessionApi.Sync ? session.BeginTransaction() : await session.BeginTransactionAsync();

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

    private static async ValueTask InsertMultiple<TEntity>(
        IStatelessSession session,
        SessionApi api,
        List<TEntity> entities
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.InsertMultiple(entities);
        }
        else
        {
            await session.InsertMultipleAsync(entities);
        }
    }

    private static async ValueTask UpdateMultiple<TEntity>(
        IStatelessSession session,
        SessionApi api,
        List<TEntity> entities
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.UpdateMultiple(entities);
        }
        else
        {
            await session.UpdateMultipleAsync(entities);
        }
    }

    private static async ValueTask DeleteMultiple<TEntity>(
        IStatelessSession session,
        SessionApi api,
        List<TEntity> entities
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.DeleteMultiple(entities);
        }
        else
        {
            await session.DeleteMultipleAsync(entities);
        }
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private async Task<long> CountAsync(string table, IEnumerable<Guid> ids)
    {
        var count = 0L;

        foreach (var id in ids)
        {
            await using var command = database.DataSource.CreateCommand(
                $"SELECT count(*) FROM {table} WHERE id = $1"
            );

            command.Parameters.Add(new NpgsqlParameter { Value = id });
            count += (long)(await command.ExecuteScalarAsync())!;
        }

        return count;
    }

    private async Task<uint> XminAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT xmin::text::bigint FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (uint)(long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> TitleAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT title FROM boards WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return await command.ExecuteScalarAsync() as string;
    }

    private async Task<Guid> BoardOfAsync(Guid cardId)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT board_id FROM cards WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = cardId });

        return (Guid)(await command.ExecuteScalarAsync())!;
    }
}
