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
/// The converted versions of ADR-0030 through the multiple writes of a stateless session
/// (ADR-0033, Decision 4) against a real PostgreSQL: a counter that is <c>null</c> until the insert
/// seeds it, and an <c>xmin</c> that is a nullable value object until the statement returns it.
/// Each is imported with <c>InsertMultiple</c> and then updated with <c>UpdateMultiple</c>, by the
/// session that inserted it and by another one that takes the instances as they are. The single
/// writes of the same entities are in <see cref="StatelessWriteScenarios"/>. A suite inherits them
/// with <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class StatelessConvertedVersionScenarios(ScenarioDatabase database)
{
    private const int Rows = 3;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportOfNullCountersSeedsEveryRowAndEveryLaterUpdateChecksTheSeed(
        SessionApi api
    )
    {
        var notes = NewRevisionNotes();

        await using (var session = Factory().OpenStatelessSession())
        {
            await session.InsertMultiple(api, notes);

            foreach (var note in notes)
            {
                await Assert.That(note.Revision).IsEqualTo(new Revision(1));
                await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(1L);
            }

            Edit(notes, "edited");
            await session.UpdateMultiple(api, notes);

            foreach (var note in notes)
            {
                await Assert.That(note.Revision).IsEqualTo(new Revision(2));
                await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(2L);
            }
        }

        // Another session takes the instances as they are: the counter they carry is the rows'.
        Edit(notes, "edited again");

        await using (var other = Factory().OpenStatelessSession())
        {
            await other.UpdateMultiple(api, notes);
        }

        foreach (var note in notes)
        {
            await Assert.That(note.Revision).IsEqualTo(new Revision(3));
            await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(3L);
            await Assert.That(await BodyAsync("revision_notes", note.Id)).IsEqualTo("edited again");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportOfNullCountersLeavesThemNullWhenTheCallFailsAndTheRetryIsNotStale(
        SessionApi api
    )
    {
        var existing = new RevisionNote(Guid.NewGuid(), "existing");
        var notes = NewRevisionNotes();

        notes.Add(new RevisionNote(existing.Id, "duplicate key"));

        await using var session = Factory().OpenStatelessSession();

        await session.Insert(api, existing);

        await Assert
            .That(async () => await session.InsertMultiple(api, notes))
            .Throws<PostgresException>();

        // The call was undone, so no row was written and no instance was seeded.
        foreach (var note in notes)
        {
            await Assert.That(note.Revision).IsNull();
        }

        await Assert.That(await CountAsync("revision_notes", notes.Take(Rows))).IsEqualTo(0L);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        notes.RemoveAt(Rows);

        await session.InsertMultiple(api, notes);
        Edit(notes, "after the retry");
        await session.UpdateMultiple(api, notes);

        foreach (var note in notes)
        {
            await Assert.That(note.Revision).IsEqualTo(new Revision(2));
            await Assert.That(await RevisionAsync(note.Id)).IsEqualTo(2L);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportOfNullableXminsStoresEachRowsOwnXminAndLaterUpdatesCheckIt(
        SessionApi api
    )
    {
        var notes = NewStampedNotes();

        await using (var session = Factory().OpenStatelessSession())
        {
            await session.InsertMultiple(api, notes);

            await AssertEveryVersionIsTheRowsXmin(notes);

            var inserted = notes.Select(note => note.Version).ToArray();

            Edit(notes, "edited");
            await session.UpdateMultiple(api, notes);

            await AssertEveryVersionIsTheRowsXmin(notes);

            for (var index = 0; index < notes.Count; index++)
            {
                await Assert.That(notes[index].Version).IsNotEqualTo(inserted[index]);
            }
        }

        var updated = notes.Select(note => note.Version).ToArray();

        // Another session takes the instances as they are: the xmin they carry is the rows'.
        Edit(notes, "edited again");

        await using (var other = Factory().OpenStatelessSession())
        {
            await other.UpdateMultiple(api, notes);
        }

        await AssertEveryVersionIsTheRowsXmin(notes);

        for (var index = 0; index < notes.Count; index++)
        {
            await Assert.That(notes[index].Version).IsNotEqualTo(updated[index]);
            await Assert
                .That(await BodyAsync("stamped_notes", notes[index].Id))
                .IsEqualTo("edited again");
        }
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
        await Assert.That(updated!.Value).IsEqualTo(new RowVersion(await XminAsync(note.Id)));

        note.Edit("third");
        await session.Update(api, note);

        await Assert.That(note.Version).IsNotEqualTo(updated);
        await Assert.That(await BodyAsync("stamped_notes", note.Id)).IsEqualTo("third");
        await Assert.That(note.Version!.Value).IsEqualTo(new RowVersion(await XminAsync(note.Id)));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableXminOutdatedByAnotherSessionMakesTheCallStaleAndChangesNoInstance(
        SessionApi api
    )
    {
        var notes = NewStampedNotes();

        await using var writer = Factory().OpenStatelessSession();

        await writer.InsertMultiple(api, notes);

        var versions = notes.Select(note => note.Version).ToArray();

        // Another session changes the middle row, so the instance the writer holds is outdated.
        var current = (await Read(notes[1].Id, api))!;

        current.Edit("changed by another session");

        await using (var other = Factory().OpenStatelessSession())
        {
            await other.Update(api, current);
        }

        Edit(notes, "renamed");

        await Assert
            .That(async () => await writer.UpdateMultiple(api, notes))
            .Throws<StaleObjectStateException>();

        // The call was undone and none of the instances took a version.
        await Assert.That(await BodyAsync("stamped_notes", notes[0].Id)).IsEqualTo("body 0");
        await Assert
            .That(await BodyAsync("stamped_notes", notes[1].Id))
            .IsEqualTo("changed by another session");
        await Assert.That(await BodyAsync("stamped_notes", notes[2].Id)).IsEqualTo("body 2");
        await Assert.That(notes.Select(note => note.Version).SequenceEqual(versions)).IsTrue();
        await Assert.That(writer.State).IsEqualTo(SessionState.Open);
    }

    private static List<RevisionNote> NewRevisionNotes() =>
        Enumerable
            .Range(0, Rows)
            .Select(index => new RevisionNote(Guid.NewGuid(), $"body {index}"))
            .ToList();

    private static List<StampedNote> NewStampedNotes() =>
        Enumerable
            .Range(0, Rows)
            .Select(index => new StampedNote(Guid.NewGuid(), $"body {index}"))
            .ToList();

    private static void Edit(IEnumerable<RevisionNote> notes, string body)
    {
        foreach (var note in notes)
        {
            note.Edit(body);
        }
    }

    private static void Edit(IEnumerable<StampedNote> notes, string body)
    {
        foreach (var note in notes)
        {
            note.Edit(body);
        }
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<StampedNotePersistence, StampedNote, Guid, StampedNoteSnapshot>();
            catalog.Add<RevisionNotePersistence, RevisionNote, Guid, RevisionNoteSnapshot>();
        });

    /// <summary>Reads a row into a new instance through a session that tracks it, as another job would.</summary>
    private async Task<StampedNote?> Read(Guid id, SessionApi api)
    {
        await using var session = Factory().OpenSession();

        return await session.Get<StampedNote, Guid>(api, id);
    }

    private async Task AssertEveryVersionIsTheRowsXmin(IEnumerable<StampedNote> notes)
    {
        foreach (var note in notes)
        {
            await Assert.That(note.Version).IsNotNull();
            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync(note.Id)));
        }
    }

    private async Task<long> CountAsync(string table, IEnumerable<RevisionNote> notes)
    {
        var count = 0L;

        foreach (var note in notes)
        {
            await using var command = database.DataSource.CreateCommand(
                $"SELECT count(*) FROM {table} WHERE id = $1"
            );

            command.Parameters.Add(new NpgsqlParameter { Value = note.Id });
            count += (long)(await command.ExecuteScalarAsync())!;
        }

        return count;
    }

    private async Task<long> RevisionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT revision FROM revision_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<uint> XminAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT xmin::text::bigint FROM stamped_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (uint)(long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> BodyAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT body FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return await command.ExecuteScalarAsync() as string;
    }
}
