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
/// A collection belongs to the session that loaded it (ADR-0009, Decision 3): an entity another
/// session loaded, met by this one through <c>Add</c>, <c>Delete</c> or <c>Initialize</c>, gets
/// collections of this session, whatever happened to the first.
/// </summary>
public sealed class CollectionSessionBoundaryTests
{
    private static List<string> Written(SessionScenario scenario) =>
        [
            .. scenario
                .Database.Commands.Select(command => command.Sql)
                .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal)),
        ];

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnAlbumLoadedByADisposedSessionLoadsItsTracksThroughThisOne(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        first.Dispose();
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var second = scenario.Factory.OpenSession();

        second.Delete(album);
        await second.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack, DeleteAlbum])).IsTrue();
    }

    [Test]
    public async Task DeletingAnAlbumLoadedByAnotherOpenSessionDoesNotLoadThroughThatSession()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var second = scenario.Factory.OpenSession();

        second.Delete(album);
        second.Flush();

        // The track was loaded by the second session: the first never saw it, so this get selects.
        var commands = scenario.Database.Commands.Count;

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        _ = first.Get<Track, Guid>(Id(1));

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(commands + 1);
    }

    [Test]
    public async Task AddingAnAlbumLoadedByADisposedSessionGivesItsCollectionsToThisSession()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        first.Dispose();

        await using var second = scenario.Factory.OpenSession();

        second.Add(album);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task DeletingThenAddingAnAlbumLoadedByADisposedSessionGivesItsCollectionsToThisSession()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        first.Dispose();

        await using var second = scenario.Factory.OpenSession();

        second.Delete(album);
        second.Add(album);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task AddingAnAlbumWhoseLoadedTracksAnotherSessionLoadedInsertsThem()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;
        _ = album.Tracks.Single();

        first.Dispose();

        await using var second = scenario.Factory.OpenSession();

        // The album is new to this session, as a plain list would be: its members are inserted.
        second.Add(album);
        second.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    public async Task AnInitializedCollectionOfADisposedSessionStaysInitializedWhenThisSessionTakesTheAlbum()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        first.Dispose();

        await using var second = scenario.Factory.OpenSession();

        second.Delete(album);
        second.Add(album);
        await second.InitializeAsync(album.Tracks);

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();
        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingACollectionOfAnotherSessionIsRefused(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;

        await using var second = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
            {
                if (api == SessionApi.Sync)
                {
                    second.Initialize(album.Tracks);
                }
                else
                {
                    await second.InitializeAsync(album.Tracks);
                }
            })
            .Throws<ArgumentException>();

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();
    }
}
