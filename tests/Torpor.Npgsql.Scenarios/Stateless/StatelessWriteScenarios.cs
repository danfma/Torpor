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

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullConvertedCounterIsSeededByTheInsertAndEveryLaterUpdateChecksIt(
        SessionApi api
    )
    {
        var note = new RevisionNote(Guid.NewGuid(), "draft");

        await using (var session = Factory().OpenStatelessSession())
        {
            await Write(session, api, StatelessKind.Insert, note);

            await Assert.That(note.Revision).IsEqualTo(new Revision(1));
            await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(1L);

            note.Edit("edited");
            await Write(session, api, StatelessKind.Update, note);

            await Assert.That(note.Revision).IsEqualTo(new Revision(2));
        }

        // Another session takes the instance as it is: the counter it carries is the row's.
        note.Edit("edited again");

        await using (var other = Factory().OpenStatelessSession())
        {
            await Write(other, api, StatelessKind.Update, note);
        }

        await Assert.That(note.Revision).IsEqualTo(new Revision(3));
        await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(3L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableConvertedXminIsStoredByTheInsertAndCheckedByTheUpdate(SessionApi api)
    {
        var note = new StampedNote(Guid.NewGuid(), "first");

        await using (var session = Factory().OpenStatelessSession())
        {
            await Write(session, api, StatelessKind.Insert, note);

            await Assert.That(note.Version).IsNotNull();
            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await StampedXminAsync(note.Id)));
        }

        var inserted = note.Version;

        note.Edit("second");

        await using (var other = Factory().OpenStatelessSession())
        {
            await Write(other, api, StatelessKind.Update, note);
        }

        await Assert.That(note.Version).IsNotEqualTo(inserted);
        await Assert
            .That(note.Version!.Value)
            .IsEqualTo(new RowVersion(await StampedXminAsync(note.Id)));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableXminIsCheckedByTheUpdateOfTheSessionThatInsertedIt(SessionApi api)
    {
        var note = new StampedNote(Guid.NewGuid(), "first");

        await using var session = Factory().OpenStatelessSession();

        await session.Insert(api, note);

        var inserted = note.Version;

        await Assert.That(inserted).IsNotNull();

        note.Edit("second");
        await session.Update(api, note);

        var updated = note.Version;

        await Assert.That(updated).IsNotEqualTo(inserted);
        await Assert
            .That(updated!.Value)
            .IsEqualTo(new RowVersion(await StampedXminAsync(note.Id)));

        note.Edit("third");
        await session.Update(api, note);

        await Assert.That(note.Version).IsNotEqualTo(updated);
        await Assert.That(await StampedBodyAsync(note.Id)).IsEqualTo("third");
        await Assert
            .That(note.Version!.Value)
            .IsEqualTo(new RowVersion(await StampedXminAsync(note.Id)));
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
            catalog.Add<StampedNotePersistence, StampedNote, Guid, StampedNoteSnapshot>();
            catalog.Add<RevisionNotePersistence, RevisionNote, Guid, RevisionNoteSnapshot>();
        });

    private async Task<uint> XminAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT xmin::text::bigint FROM boards WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (uint)(long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> RevisionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT revision FROM revision_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<uint> StampedXminAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT xmin::text::bigint FROM stamped_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (uint)(long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> StampedBodyAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT body FROM stamped_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return await command.ExecuteScalarAsync() as string;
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
