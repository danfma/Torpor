using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// <c>ISession.Evict</c> and <c>Clear</c> over the collections of the albums domain (ADR-0031): the
/// cascade along the edges that both persist and remove, the bags of an evicted owner, and the
/// compaction of the entries that keeps the batch loading where it was.
/// </summary>
public sealed class EvictionTests
{
    private static readonly Guid BookmarkId = Guid.Parse("e0000000-0000-0000-0000-000000000001");

    private static Guid AlbumOf(int number) => new($"a0000000-0000-0000-0000-{number:D12}");

    private static List<string> Written(SessionScenario scenario) =>
        [
            .. scenario
                .Database.Commands.Select(command => command.Sql)
                .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal)),
        ];

    /// <summary>Opens a session that tracks the given number of albums, read one by one.</summary>
    private static (SessionScenario Scenario, ISession Session, Album[] Albums) OpenAlbums(
        int count
    )
    {
        var scenario = Open();

        for (var number = 1; number <= count; number++)
        {
            scenario.Database.ReturnsRow(AlbumRow(AlbumOf(number), $"Album {number}"));
        }

        var session = scenario.Factory.OpenSession();

        var albums = Enumerable
            .Range(1, count)
            .Select(number => session.Get<Album, Guid>(AlbumOf(number))!)
            .ToArray();

        return (scenario, session, albums);
    }

    /// <summary>Reads the album and its two tracks, which the session then tracks.</summary>
    private static async Task<Album> ReadAlbumWithTracks(
        SessionScenario scenario,
        ISession session,
        SessionApi api
    )
    {
        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "So What", AlbumId),
            [Values(Id(2), "Blue in Green", AlbumId)]
        );

        var album = await session.Get<Album, Guid>(api, AlbumId);

        await session.Initialize(api, album!.Tracks);

        return album;
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAnAlbumEvictsItsLoadedTracksAndKeepsItsGuests(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = await ReadAlbumWithTracks(scenario, session, api);

        scenario.Database.ReturnsRow(GuestRow(Id(3), "Coltrane", AlbumId));
        await session.Initialize(api, album.Guests);

        var tracks = album.Tracks.ToArray();
        var guest = album.Guests.Single();

        session.Evict(album);

        await Assert.That(session.Contains(album)).IsFalse();
        await Assert.That(tracks.Any(session.Contains)).IsFalse();
        await Assert.That(session.Contains(guest)).IsTrue();

        tracks[0].Retitle("Changed");
        album.Retitle("Changed");
        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAnAddedAlbumEvictsTheTracksAndCreditsAddedWithIt(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");
        var credit = new Credit(Id(2), "Miles Davis");

        album.AddTrack(track);
        track.AddCredit(credit);
        session.Add(album);
        session.Add(track);
        session.Add(credit);
        session.Evict(album);

        await Assert.That(session.Contains(track)).IsFalse();
        await Assert.That(session.Contains(credit)).IsFalse();

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task EvictingAPlaylistKeepsTheBookmarksItOnlyPersists()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow([
            ("id", BookmarkId),
            ("note", "the solo"),
            ("playlist_id", PlaylistId),
        ]);

        await using var session = scenario.Factory.OpenSession();
        var playlist = session.Get<Playlist, Guid>(PlaylistId)!;
        var bookmark = playlist.Bookmarks.Single();

        session.Evict(playlist);

        await Assert.That(session.Contains(playlist)).IsFalse();
        await Assert.That(session.Contains(bookmark)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheUninitializedTracksOfAnEvictedAlbumRefuseToLoad(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = await session.Get<Album, Guid>(api, AlbumId);

        session.Evict(album!);

        var read = await Assert
            .That(() => album!.Tracks.Count())
            .Throws<LazyInitializationException>();

        await Assert.That(read!.Message).Contains("evicted");
        await Assert
            .That(() => album!.AddTrack(new Track(Id(1), "So What")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(async () => await session.Initialize(api, album!.Tracks))
            .Throws<ArgumentException>();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ClearingTheSessionDetachesTheBagsOfEveryAlbum()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Clear();

        await Assert.That(() => album.Tracks.Count()).Throws<LazyInitializationException>();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheInitializedTracksOfAnEvictedAlbumStayReadable(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = await ReadAlbumWithTracks(scenario, session, api);
        var sent = scenario.Database.Commands.Count;

        session.Evict(album);

        await Assert
            .That(
                album
                    .Tracks.Select(track => track.Title)
                    .SequenceEqual(["So What", "Blue in Green"])
            )
            .IsTrue();
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(sent);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingAnEvictedAlbumAgainInsertsItWithItsTracks(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = await ReadAlbumWithTracks(scenario, session, api);

        session.Evict(album);
        session.Add(album);
        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack, InsertTrack]))
            .IsTrue();
        await Assert.That(album.Tracks.All(session.Contains)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAlbumReadAgainAfterEvictionTakesBackTheTrackRemovedFromTheEvictedOne(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var evicted = await ReadAlbumWithTracks(scenario, session, api);
        var removed = evicted.Tracks.First();

        evicted.RemoveTrack(removed);
        session.Evict(evicted);

        await Assert.That(session.Contains(removed)).IsFalse();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "So What", AlbumId),
            [Values(Id(2), "Blue in Green", AlbumId)]
        );

        var read = await session.Get<Album, Guid>(api, AlbumId);

        await session.Initialize(api, read!.Tracks);
        await session.Flush(api);

        await Assert.That(read.Tracks.Count()).IsEqualTo(2);
        await Assert.That(read.Tracks.Contains(removed)).IsFalse();
        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task ABatchLeavesOutAnEvictedOwner()
    {
        var (scenario, session, albums) = OpenAlbums(4);

        await using var open = session;

        session.Evict(albums[1]);
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();

        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(SelectGuestsOfAlbums);
        await Assert
            .That(scenario.Database.Commands[^1].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(3)},{AlbumOf(4)}");
    }

    [Test]
    public async Task CompactingTheEntriesKeepsWhereTheNextBatchStarts()
    {
        var (scenario, session, albums) = OpenAlbums(40);

        await using var open = session;

        // Ten batches of three initialize the guests of the first thirty albums.
        for (var first = 0; first < 30; first += 3)
        {
            scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
            _ = albums[first].Guests.Count();
        }

        // Twenty evicted albums of forty leave half the entries forgotten: the table compacts.
        for (var index = 0; index < 20; index++)
        {
            session.Evict(albums[index]);
        }

        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        _ = albums[39].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[^1].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(40)},{AlbumOf(31)},{AlbumOf(32)}");
        await Assert.That(albums.Skip(20).All(session.Contains)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompactingTheEntriesKeepsTheOrderOfTheInserts(SessionApi api)
    {
        var (scenario, session, albums) = OpenAlbums(20);

        await using var open = session;
        var added = Enumerable
            .Range(41, 4)
            .Select(number => new Album(AlbumOf(number), $"Album {number}"))
            .ToArray();

        foreach (var album in added)
        {
            session.Add(album);
        }

        foreach (var album in albums)
        {
            session.Evict(album);
        }

        await session.Flush(api);

        var inserts = scenario
            .Database.Commands.Where(command => command.Sql == InsertAlbum)
            .Select(command => command.ParameterText)
            .ToArray();

        await Assert
            .That(
                inserts.SequenceEqual(
                    added.Select(album => $"Guid:{album.Id} | String:{album.Title}")
                )
            )
            .IsTrue();
    }
}
