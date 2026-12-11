using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// A child read through its owner's collection holds the owner as loaded (ADR-0022, Decision 4): the
/// owner is in hand, so it costs a store and no lookup, and the key is unchanged, so nothing is dirty.
/// A tracked child that names another key, or already holds a target, keeps its reference.
/// </summary>
public sealed class OwnerAdoptionTests
{
    [Test]
    public async Task AChildReadByALazyLoadHoldsItsOwnerAsLoadedAndTheRowStaysClean()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        await Assert.That(track.Album.IsLoaded).IsTrue();
        await Assert.That(ReferenceEquals(track.Album.Target, album)).IsTrue();

        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ATrackedChildWithTheOwnersKeyBecomesLoadedAndOneWithAnotherKeyKeepsIt()
    {
        var scenario = Open();
        var same = Id(1);
        var other = Id(2);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(same, "So What", AlbumId));
        scenario.Database.ReturnsRow(TrackRow(other, "Freddie", OtherAlbumId));
        scenario.Database.ReturnsRows(
            TrackRow(same, "So What", AlbumId),
            [Values(other, "Freddie", AlbumId)]
        );

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var trackedSame = session.Get<Track, Guid>(same)!;
        var trackedOther = session.Get<Track, Guid>(other)!;

        _ = album.Tracks.Count();

        await Assert.That(ReferenceEquals(trackedSame.Album.Target, album)).IsTrue();

        // The row names the owner, but the tracked child holds another key: it is never overwritten.
        await Assert.That(trackedOther.Album.IsLoaded).IsFalse();
        await Assert.That(trackedOther.Album.Key).IsEqualTo(OtherAlbumId);
    }

    [Test]
    public async Task AChildWhoseReferenceIsLoadedAlreadyKeepsTheTargetItHolds()
    {
        var scenario = Open();
        var id = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(id, "So What", AlbumId));
        scenario.Database.ReturnsRow(TrackRow(id, "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var tracked = session.Get<Track, Guid>(id)!;
        var twin = new Album(AlbumId, "Twin");

        tracked.PlaceOn(twin);
        _ = album.Tracks.Count();

        await Assert.That(ReferenceEquals(tracked.Album.Target, twin)).IsTrue();
    }

    [Test]
    public async Task ChildrenReadByAFetchedCollectionHoldTheirOwnerAsLoaded()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();

        var albums = session.Query<Album>().Fetch(AlbumAssociations.Tracks).List();

        await Assert
            .That(ReferenceEquals(albums[0].Tracks.Single().Album.Target, albums[0]))
            .IsTrue();
    }
}
