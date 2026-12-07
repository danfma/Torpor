using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// What a delete cascade does and does not delete (ADR-0009, Decision 5): the orphans of the
/// removed owner, the members that were never inserted, the members of a forgotten owner, and the
/// children of an instance the session never saw.
/// </summary>
public sealed class CollectionDeleteCascadeTests
{
    private static List<string> Written(SessionScenario scenario) =>
        [
            .. scenario
                .Database.Commands.Select(command => command.Sql)
                .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal)),
        ];

    private static List<ExecutedCommand> Writes(SessionScenario scenario) =>
        [
            .. scenario.Database.Commands.Where(command =>
                !command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
            ),
        ];

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentAlsoDeletesTheOrphansRemovedFromItsCollectionBefore(
        SessionApi api
    )
    {
        var scenario = Open();
        var (removed, kept) = (Id(1), Id(2));

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        scenario.Database.ReturnsRows(
            TrackRow(removed, "So What", AlbumId),
            [Values(kept, "Freddie", AlbumId)]
        );

        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = await session.Get<Album, Guid>(api, AlbumId);

        album!.RemoveTrack(album.Tracks.Single(track => track.Id == removed));
        session.Delete(album);
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert.That(writes.Select(write => write.Sql).Last()).IsEqualTo(DeleteAlbum);

        await Assert
            .That(
                writes
                    .Where(write => write.Sql == DeleteTrack)
                    .Select(write => write.ParameterText)
                    .Order()
                    .SequenceEqual(new[] { $"Guid:{removed}", $"Guid:{kept}" }.Order())
            )
            .IsTrue();

        await Assert.That(writes).Count().IsEqualTo(3);
    }

    [Test]
    public async Task DeletingAParentWhoseCollectionDeletesOrphansButNotRemoveStillDeletesTheOrphans()
    {
        var scenario = Open();
        var (removed, kept) = (Id(1), Id(2));

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Evening"));

        scenario.Database.ReturnsRows(
            [("id", removed), ("note", "A"), ("playlist_id", PlaylistId)],
            [Values(kept, "B", PlaylistId)]
        );

        scenario.Database.ReturnsNoRow(AlbumScenario.EntryColumns);

        await using var session = scenario.Factory.OpenSession();
        var playlist = session.Get<Playlist, Guid>(PlaylistId)!;

        playlist.RemoveBookmark(playlist.Bookmarks.Single(bookmark => bookmark.Id == removed));
        session.Delete(playlist);
        session.Flush();

        await Assert
            .That(Written(scenario).SequenceEqual([DeleteBookmark, DeletePlaylist]))
            .IsTrue();

        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{removed}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentDoesNotDeleteAMemberNeverInsertedInALoadedCollection(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = await session.Get<Album, Guid>(api, AlbumId);

        _ = album!.Reviews.Count();
        album.AddReview(new Review(Id(1), "Never inserted"));
        session.Delete(album);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeleteAlbum])).IsTrue();
    }

    [Test]
    public async Task DeletingAParentDeletesAMemberItsOwnFlushInserted()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Reviews.Count();
        album.AddReview(new Review(Id(1), "Inserted"));
        session.Flush();
        session.Delete(album);
        session.Flush();

        await Assert
            .That(Written(scenario).SequenceEqual([InsertReview, DeleteReview, DeleteAlbum]))
            .IsTrue();
    }

    [Test]
    public async Task DeletingANewParentLeavesALoadedMemberTheDomainMovedIntoItAlone()
    {
        var scenario = Open();
        var moved = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(moved, "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var loaded = session.Get<Album, Guid>(AlbumId)!;
        var track = loaded.Tracks.Single();
        var created = new Album(OtherAlbumId, "Blue");

        created.AddTrack(track);
        session.Add(created);
        session.Delete(created);
        session.Flush();

        await Assert.That(Written(scenario)).DoesNotContain(DeleteTrack);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnInstanceTheSessionNeverSawLoadsAndDeletesTheChildrenTheDatabaseHolds(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();

        session.Delete(new Album(AlbumId, "Kind"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack, DeleteAlbum])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{Id(1)}");
    }

    [Test]
    public async Task DeletingAnUnseenInstanceDoesNotDeleteTheMembersItsOwnListHoldsThatTheDatabaseDoesNot()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(9), "Never inserted"));
        session.Delete(album);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack, DeleteAlbum])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{Id(1)}");
    }

    [Test]
    public async Task DeletingAnUnseenInstanceAgainAfterAddingItBackStillDeletesTheChildrenTheDatabaseHolds()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        session.Delete(album);
        session.Add(album);
        session.Delete(album);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack, DeleteAlbum])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{Id(1)}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentLeavesAMemberTheDomainAlreadyMovedToAnotherParent(
        SessionApi api
    )
    {
        var scenario = Open();
        var moved = Id(1);

        scenario.Database.ReturnsRow(TrackRow(moved, "So What", AlbumId));
        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(moved, "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var track = (await session.Get<Track, Guid>(api, moved))!;
        var removed = (await session.Get<Album, Guid>(api, AlbumId))!;
        var target = new Album(OtherAlbumId, "Blue");

        // The domain moved the track to another album in memory; the load by the removed album's
        // key still returns its row, and the tracked instance now names the other album.
        target.AddTrack(track);
        session.Add(target);
        session.Delete(removed);
        await session.Flush(api);

        await Assert.That(Written(scenario)).DoesNotContain(DeleteTrack);
        await Assert.That(Written(scenario)).Contains(DeleteAlbum);
    }
}
