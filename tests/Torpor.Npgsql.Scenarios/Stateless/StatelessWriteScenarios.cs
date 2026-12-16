using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// The single writes of a stateless session (ADR-0033) against a real PostgreSQL, for what a scripted
/// driver cannot prove: the <c>xmin</c> an insert and an update return and the next update checks,
/// and a stale update when another session changed the row. The tables are those of the row-version
/// scenarios. A suite inherits them with <c>[InheritsTests]</c> and supplies the database, so they
/// run under JIT and Native AOT.
/// </summary>
public abstract class StatelessWriteScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertAndAnUpdateStoreTheXminTheStatementReturnedAndTheNextOneChecksIt(
        SessionApi api
    )
    {
        var board = new Board(Guid.NewGuid(), "first");

        await using var session = Factory().OpenStatelessSession();

        await Write(session, api, StatelessKind.Insert, board);

        var inserted = board.RowVersion;

        await Assert.That(inserted).IsNotEqualTo(0u);
        await Assert.That(await XminAsync(board.Id)).IsEqualTo(inserted);

        board.Rename("second");

        await Write(session, api, StatelessKind.Update, board);

        await Assert.That(board.RowVersion).IsNotEqualTo(inserted);
        await Assert.That(await XminAsync(board.Id)).IsEqualTo(board.RowVersion);

        board.Rename("third");

        await Write(session, api, StatelessKind.Update, board);

        await Assert.That(await TitleAsync(board.Id)).IsEqualTo("third");
        await Assert.That(await XminAsync(board.Id)).IsEqualTo(board.RowVersion);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateFromAnInstanceThatAnotherSessionOutdatedIsStaleAndChangesNothing(
        SessionApi api
    )
    {
        var board = new Board(Guid.NewGuid(), "first");

        await using var writer = Factory().OpenStatelessSession();

        await Write(writer, api, StatelessKind.Insert, board);

        // A second session reads the row at the version the insert gave it.
        await using var reader = Factory().OpenSession();

        var outdated = (await reader.Get<Board, Guid>(api, board.Id))!;

        board.Rename("winner");
        await Write(writer, api, StatelessKind.Update, board);

        outdated.Rename("loser");

        await using var loser = Factory().OpenStatelessSession();

        await Assert
            .That(async () => await Write(loser, api, StatelessKind.Update, outdated))
            .Throws<StaleObjectStateException>()
            .WithMessageContaining(nameof(Board));

        await Assert.That(loser.State).IsEqualTo(SessionState.Open);
        await Assert.That(await TitleAsync(board.Id)).IsEqualTo("winner");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteOfARowThatIsGoneIsStaleAndADeleteOfARowRemovesIt(SessionApi api)
    {
        var board = new Board(Guid.NewGuid(), "first");

        await using var session = Factory().OpenStatelessSession();

        await Write(session, api, StatelessKind.Insert, board);
        await Write(session, api, StatelessKind.Delete, board);

        await Assert.That(await TitleAsync(board.Id)).IsNull();

        await Assert
            .That(async () => await Write(session, api, StatelessKind.Delete, board))
            .Throws<StaleObjectStateException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    private enum StatelessKind
    {
        Insert,
        Update,
        Delete,
    }

    private static async ValueTask Write<TEntity>(
        IStatelessSession session,
        SessionApi api,
        StatelessKind kind,
        TEntity entity
    )
        where TEntity : class
    {
        switch (kind, api)
        {
            case (StatelessKind.Insert, SessionApi.Sync):
                session.Insert(entity);

                break;
            case (StatelessKind.Insert, _):
                await session.InsertAsync(entity);

                break;
            case (StatelessKind.Update, SessionApi.Sync):
                session.Update(entity);

                break;
            case (StatelessKind.Update, _):
                await session.UpdateAsync(entity);

                break;
            case (_, SessionApi.Sync):
                session.Delete(entity);

                break;
            default:
                await session.DeleteAsync(entity);

                break;
        }
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private async Task<uint> XminAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT xmin::text::bigint FROM boards WHERE id = $1"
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
}
