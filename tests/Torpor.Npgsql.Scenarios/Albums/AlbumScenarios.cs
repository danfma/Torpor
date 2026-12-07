using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Albums;

/// <summary>
/// One-to-many collections against a real PostgreSQL with real <c>FOREIGN KEY</c> constraints
/// (ADR-0009): cascaded inserts parent first, orphan deletion, and a delete cascade that must remove
/// children before the parent or the database refuses. A suite inherits them with
/// <c>[InheritsTests]</c> and supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class AlbumScenarios
{
    private readonly ScenarioDatabase _database;

    protected AlbumScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewAlbumWithItsTracksAndCreditsIsInsertedParentFirstWithItsKeys(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var album = new Album(Guid.NewGuid(), "Kind of Blue");
        var track = new Track(Guid.NewGuid(), "So What");

        album.AddTrack(track);
        track.AddCredit(new Credit(Guid.NewGuid(), "Miles Davis"));
        session.Add(album);
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(track.Id)).IsEqualTo(album.Id);
        await Assert.That(await scenario.Albums.CountCreditsOfAsync(track.Id)).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheLazyCollectionLoadsTheTracksOfTheAlbumInANewSession(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(first, "So What", album);
        await scenario.Albums.InsertTrackAsync(second, "Freddie Freeloader", album);
        await scenario.Albums.InsertAlbumAsync(Guid.NewGuid(), "Another, with no tracks");

        await using var session = scenario.Factory.OpenSession();
        var loaded = (await session.Get<Album, Guid>(api, album))!;

        await session.InitializeAsync(loaded.Tracks);

        await Assert
            .That(
                loaded
                    .Tracks.Select(track => track.Id)
                    .Order()
                    .SequenceEqual(new[] { first, second }.Order())
            )
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingATrackDeletesItsRowAndOnlyThatRow(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var (kept, removed) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(kept, "So What", album);
        await scenario.Albums.InsertTrackAsync(removed, "Blue in Green", album);

        await using var session = scenario.Factory.OpenSession();
        var loaded = (await session.Get<Album, Guid>(api, album))!;

        await session.InitializeAsync(loaded.Tracks);
        loaded.RemoveTrack(loaded.Tracks.Single(track => track.Id == removed));
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(removed)).IsNull();
        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(kept)).IsEqualTo(album);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnAlbumDeletesItsTracksAndCreditsBeforeItsRow(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var track = Guid.NewGuid();

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(track, "So What", album);
        await scenario.Albums.InsertCreditAsync(Guid.NewGuid(), "Miles Davis", track);

        await using var session = scenario.Factory.OpenSession();
        var loaded = (await session.Get<Album, Guid>(api, album))!;

        session.Delete(loaded);

        // The foreign keys refuse an album row deleted before its tracks, or a track before its credits.
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(track)).IsNull();
        await Assert.That(await scenario.Albums.CountCreditsOfAsync(track)).IsEqualTo(0);
        await Assert.That(scenario.Statements).Contains("DELETE FROM \"albums\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnAlbumAlsoDeletesTheTracksRemovedFromItsCollectionBefore(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var (removed, kept) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(removed, "Blue in Green", album);
        await scenario.Albums.InsertTrackAsync(kept, "So What", album);

        await using var session = scenario.Factory.OpenSession();
        var loaded = (await session.Get<Album, Guid>(api, album))!;

        await session.InitializeAsync(loaded.Tracks);
        loaded.RemoveTrack(loaded.Tracks.Single(track => track.Id == removed));
        session.Delete(loaded);

        // The removed track still references the album in the database: the foreign key refuses
        // the album's DELETE unless the orphan is deleted with it.
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(removed)).IsNull();
        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(kept)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnInstanceTheSessionNeverSawDeletesTheTracksTheDatabaseHolds(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var track = Guid.NewGuid();

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(track, "So What", album);
        await scenario.Albums.InsertCreditAsync(Guid.NewGuid(), "Miles Davis", track);

        await using var session = scenario.Factory.OpenSession();

        // The instance holds no tracks, but its row has some: the cascade loads them by the key.
        session.Delete(new Album(album, "Kind of Blue"));
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(track)).IsNull();
        await Assert.That(await scenario.Albums.CountCreditsOfAsync(track)).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnInstanceTheSessionNeverSawAgainAfterAddingItBackStillDeletesTheTracks(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var track = Guid.NewGuid();

        await scenario.Albums.InsertAlbumAsync(album, "Kind of Blue");
        await scenario.Albums.InsertTrackAsync(track, "So What", album);

        await using var session = scenario.Factory.OpenSession();
        var never = new Album(album, "Kind of Blue");

        session.Delete(never);
        session.Add(never);
        session.Delete(never);

        // The foreign key refuses an album DELETE sent without the tracks the database holds.
        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(track)).IsNull();
    }
}
