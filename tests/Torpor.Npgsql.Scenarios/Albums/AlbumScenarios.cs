using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.Keys;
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
    public async Task ManyAlbumsListedInOneSessionEachLoadOnlyTheirOwnTracks(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var (first, second, third) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var firstTracks = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var thirdTracks = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };

        foreach (var (album, title) in new[] { (first, "One"), (second, "Two"), (third, "Three") })
        {
            await scenario.Albums.InsertAlbumAsync(album, title);
        }

        foreach (var track in firstTracks)
        {
            await scenario.Albums.InsertTrackAsync(track, "of one", first);
        }

        foreach (var track in thirdTracks)
        {
            await scenario.Albums.InsertTrackAsync(track, "of three", third);
        }

        await using var session = scenario.Factory.OpenSession();

        var query = session.Query<Album>().Where(AlbumColumns.Id.In(first, second, third));
        var albums = api == SessionApi.Async ? await query.ListAsync() : query.List();

        foreach (var album in albums)
        {
            await session.Initialize(api, album.Tracks);
        }

        var tracksOf = albums.ToDictionary(
            album => album.Id,
            album => album.Tracks.Select(track => track.Id).Order().ToArray()
        );

        await Assert.That(albums.Count).IsEqualTo(3);
        await Assert.That(tracksOf[first].SequenceEqual(firstTracks.Order())).IsTrue();
        await Assert.That(tracksOf[second].Length).IsEqualTo(0);
        await Assert.That(tracksOf[third].SequenceEqual(thirdTracks.Order())).IsTrue();

        var loaded = albums.Single(album => album.Id == third).Tracks.First();

        await Assert.That(await session.Get<Track, Guid>(api, loaded.Id)).IsSameReferenceAs(loaded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FourAlbumsListedInOneSessionLoadTheirGuestsInABatchOfThreeAndALoneOwner(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var guestsOf = new[] { 2, 0, 1, 3 };

        for (var i = 0; i < ids.Length; i++)
        {
            await scenario.Albums.InsertAlbumAsync(ids[i], $"Album {i}");

            for (var guest = 0; guest < guestsOf[i]; guest++)
            {
                await scenario.Albums.InsertGuestAsync(
                    Guid.NewGuid(),
                    $"Guest {i}.{guest}",
                    ids[i]
                );
            }
        }

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Album>()
            .Where(AlbumColumns.Id.In(ids[0], ids[1], ids[2], ids[3]));
        var albums = api == SessionApi.Async ? await query.ListAsync() : query.List();

        foreach (var album in albums)
        {
            await session.Initialize(api, album.Guests);
        }

        var counts = albums.ToDictionary(album => album.Id, album => album.Guests.Count());

        await Assert.That(counts.Count).IsEqualTo(4);

        for (var i = 0; i < ids.Length; i++)
        {
            await Assert.That(counts[ids[i]]).IsEqualTo(guestsOf[i]);
        }

        var guestStatements = scenario
            .Statements.Split('\n')
            .Where(statement => statement.Contains("FROM \"guests\""))
            .ToArray();

        await Assert.That(guestStatements.Length).IsEqualTo(2);
        await Assert.That(guestStatements.Count(s => s.Contains("= ANY($1)"))).IsEqualTo(1);
        await Assert.That(guestStatements.Count(s => s.Contains("\"album_id\" = $1"))).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APageOfTwoAlbumsFetchesAllThreeTracksOfEachInOneMoreStatement(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();

        for (var i = 0; i < ids.Length; i++)
        {
            await scenario.Albums.InsertAlbumAsync(ids[i], $"Fetched {i}");

            for (var track = 0; track < 3; track++)
            {
                await scenario.Albums.InsertTrackAsync(
                    Guid.NewGuid(),
                    $"Track {i}.{track}",
                    ids[i]
                );
            }
        }

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Album>()
            .Where(AlbumColumns.Id.In(ids[0], ids[1], ids[2]))
            .OrderBy(AlbumColumns.Title)
            .Take(2)
            .Fetch(AlbumAssociations.Tracks);

        var albums = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert
            .That(string.Join(",", albums.Select(album => album.Id)))
            .IsEqualTo(string.Join(",", ids.Take(2)));

        foreach (var album in albums)
        {
            await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();
            await Assert.That(album.Tracks.Count()).IsEqualTo(3);
        }

        var trackStatements = scenario
            .Statements.Split('\n')
            .Where(statement => statement.Contains("FROM \"tracks\""))
            .ToArray();

        await Assert.That(trackStatements.Length).IsEqualTo(1);
        await Assert.That(trackStatements[0]).Contains("\"album_id\" = ANY($1)");
        await Assert.That(trackStatements[0]).DoesNotContain("LIMIT");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetWithAFetchedCollectionReadsTheAlbumAndItsTracksInTwoStatements(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Albums.InsertAlbumAsync(id, "Fetched by id");
        await scenario.Albums.InsertTrackAsync(Guid.NewGuid(), "One", id);
        await scenario.Albums.InsertTrackAsync(Guid.NewGuid(), "Two", id);

        await using var session = scenario.Factory.OpenSession();

        var album =
            api == SessionApi.Async
                ? await session.GetAsync(id, AlbumAssociations.Tracks)
                : session.Get(id, AlbumAssociations.Tracks);

        await Assert.That(LazyCollections.IsInitialized(album!.Tracks)).IsTrue();
        await Assert.That(album.Tracks.Count()).IsEqualTo(2);

        var statements = scenario
            .Statements.Split('\n')
            .Where(statement => statement.Contains("SELECT"))
            .ToArray();

        await Assert.That(statements.Length).IsEqualTo(2);
        await Assert.That(statements[1]).Contains("\"album_id\" = $1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACollectionInitializedAfterItsOwnerChangedMergesTheQueuedTrackAndWritesOnlyTheChanges(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var album = Guid.NewGuid();
        var stored = Guid.NewGuid();
        var added = new Track(Guid.NewGuid(), "Added before the load");

        await scenario.Albums.InsertAlbumAsync(album, "Before");
        await scenario.Albums.InsertTrackAsync(stored, "Stored", album);

        await using var session = scenario.Factory.OpenSession();
        var loaded = (await session.Get<Album, Guid>(api, album))!;

        loaded.Retitle("After");
        loaded.AddTrack(added);

        await session.Initialize(api, loaded.Tracks);

        await Assert
            .That(
                loaded
                    .Tracks.Select(track => track.Id)
                    .Order()
                    .SequenceEqual(new[] { stored, added.Id }.Order())
            )
            .IsTrue();

        await session.Flush(api);

        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(stored)).IsEqualTo(album);
        await Assert.That(await scenario.Albums.AlbumOfTrackAsync(added.Id)).IsEqualTo(album);
        await Assert.That(await scenario.Albums.TitleOfAsync(album)).IsEqualTo("After");
        await Assert.That(await scenario.Albums.TitleOfTrackAsync(stored)).IsEqualTo("Stored");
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

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingATracksAlbumLoadsItAndAFetchedPageLoadsEveryAlbumOnce(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var first = new Album(Guid.NewGuid(), "Kind of Blue");
        var second = new Album(Guid.NewGuid(), "Blue Train");
        var tracks = new[]
        {
            new Track(Guid.NewGuid(), "A"),
            new Track(Guid.NewGuid(), "B"),
            new Track(Guid.NewGuid(), "C"),
        };

        first.AddTrack(tracks[0]);
        first.AddTrack(tracks[1]);
        second.AddTrack(tracks[2]);

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(first);
            session.Add(second);
            await session.Flush(api);
        }

        await using (var fetching = scenario.Factory.OpenSession())
        {
            var query = fetching
                .Query<Track>()
                .Where(TrackColumns.Id.In(tracks.Select(track => track.Id).ToArray()))
                .OrderBy(TrackColumns.Title)
                .Take(3)
                .Fetch(TrackAssociations.Album);

            var page = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert.That(page.All(track => track.Album.IsLoaded)).IsTrue();
            await Assert
                .That(page.Select(track => track.Album.Target).Distinct().Count())
                .IsEqualTo(2);
            await Assert.That(page[0].Album.Target).IsSameReferenceAs(page[1].Album.Target);
        }

        await using var initializing = scenario.Factory.OpenSession();
        var track = (await initializing.Get<Track, Guid>(api, tracks[2].Id))!;

        await Assert.That(track.Album.IsLoaded).IsFalse();

        await initializing.Initialize(api, track, TrackAssociations.Album);

        await Assert.That(track.Album.Target.Id).IsEqualTo(second.Id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOnlyMemberIsWrittenUnderARealForeignKeyAndTheVoucherIsInsertedFirst(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var voucher = new Voucher(Guid.NewGuid(), "WELCOME");
        var redemption = new Redemption(Guid.NewGuid());

        voucher.Redeem(redemption);

        await using (var session = scenario.Factory.OpenSession())
        {
            // The child first: only the flush order keeps the foreign key satisfied.
            session.Add(redemption);
            session.Add(voucher);
            await session.Flush(api);
        }

        await using var reload = scenario.Factory.OpenSession();
        var loaded = (await reload.Get<Redemption, Guid>(api, redemption.Id))!;

        await Assert.That(loaded.VoucherId).IsEqualTo(voucher.Id);

        // A key-only member loads through its key; the collection of the voucher names the member.
        var target = (await reload.Get<Voucher, Guid>(api, loaded.VoucherId!.Value))!;

        await reload.Initialize(api, target.Redemptions);

        await Assert.That(target.Redemptions.Single()).IsSameReferenceAs(loaded);
    }
}
