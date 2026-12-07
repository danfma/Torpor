using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// Lazy initialization of a one-to-many collection over the fake database (ADR-0009, Decision 3):
/// one tracked select by the foreign key, no auto-flush, no load for a new parent or an added member.
/// </summary>
public sealed class CollectionLoadingTests
{
    [Test]
    public async Task TheFirstReadRunsOneSelectByTheForeignKeyAndTracksTheChildren()
    {
        var scenario = Open();
        var first = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        scenario.Database.ReturnsRows(
            TrackRow(first, "So What", AlbumId),
            [Values(Id(2), "Freddie", AlbumId)]
        );

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();

        var tracks = album.Tracks.ToList();

        await Assert.That(tracks).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectTracksOfAlbum);
        await Assert.That(scenario.Database.Commands[1].ParameterText).IsEqualTo($"Guid:{AlbumId}");
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();
        await Assert.That(ReferenceEquals(session.Get<Track, Guid>(first), tracks[0])).IsTrue();
    }

    [Test]
    public async Task ASecondReadSendsNothing()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        _ = album.Tracks.Count();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task AChildTheSessionAlreadyTracksIsReturnedAsTheSameInstanceAndNotOverwritten()
    {
        var scenario = Open();
        var id = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(id, "So What", AlbumId));
        scenario.Database.ReturnsRow(TrackRow(id, "Changed in the database", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var tracked = session.Get<Track, Guid>(id)!;

        var loaded = album.Tracks.Single();

        await Assert.That(ReferenceEquals(loaded, tracked)).IsTrue();
        await Assert.That(loaded.Title).IsEqualTo("So What");
    }

    [Test]
    public async Task AChildTheSessionDeletedIsNotInTheLoadedCollection()
    {
        var scenario = Open();
        var removed = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(removed, "So What", AlbumId));

        scenario.Database.ReturnsRows(
            TrackRow(removed, "So What", AlbumId),
            [Values(Id(2), "Freddie", AlbumId)]
        );

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Delete(session.Get<Track, Guid>(removed)!);

        var titles = album.Tracks.Select(track => track.Title).ToList();

        await Assert.That(titles.SequenceEqual(["Freddie"])).IsTrue();
    }

    [Test]
    public async Task LoadingNeverFlushesPendingWrites()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.Retitle("Kind of Blue");
        _ = album.Tracks.Count();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands.Select(command => command.Sql))
            .DoesNotContain("UPDATE \"albums\" SET \"title\" = $1 WHERE \"id\" = $2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewParentsCollectionIsInitializedAndSendsNoSelect(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(1), "So What"));
        session.Add(album);

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();

        await session.Flush(api);

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();

        await Assert
            .That(
                scenario
                    .Database.Commands.Select(command => command.Sql)
                    .SequenceEqual([InsertAlbum, InsertTrack])
            )
            .IsTrue();
    }

    [Test]
    public async Task AddOnAnUninitializedCollectionLoadsNothingAndTheMemberIsInserted()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.AddTrack(new Track(Id(1), "So What"));

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();

        session.Flush();

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();

        await Assert
            .That(
                scenario
                    .Database.Commands.Select(command => command.Sql)
                    .SequenceEqual([SelectAlbum, InsertTrack])
            )
            .IsTrue();
    }

    [Test]
    public async Task AFailedLoadLeavesTheCollectionUninitializedAndItCanBeAskedAgain()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        scenario.Database.FailsCommand();

        await Assert.That(() => album.Tracks.Count()).Throws<InvalidOperationException>();
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();

        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task ReadingAnUninitializedCollectionAfterDisposeThrowsLazyInitializationException()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Dispose();

        var failure = await Assert
            .That(() => album.Tracks.Count())
            .Throws<LazyInitializationException>();

        await Assert
            .That(failure!.Message)
            .Contains("Track")
            .And.Contains("_tracks")
            .And.Contains("Album");

        await Assert.That(failure.Collection).IsEqualTo("_tracks");
        await Assert.That(failure.Identifier).IsEqualTo(AlbumId);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AnInitializedCollectionKeepsWorkingAfterDispose()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        session.Dispose();

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task AddOnAnUninitializedCollectionAfterDisposeIsRefused()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Dispose();

        await Assert
            .That(() => album.AddTrack(new Track(Id(1), "So What")))
            .Throws<LazyInitializationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializeLoadsTheCollectionSoTheNextReadDoesNoIo(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        if (api == SessionApi.Sync)
        {
            session.Initialize(album.Tracks);
        }
        else
        {
            await session.InitializeAsync(album.Tracks);
        }

        var commands = scenario.Database.Commands.Count;

        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsTrue();
        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(commands);
        await Assert.That(commands).IsEqualTo(2);
    }

    [Test]
    public async Task InitializeRefusesAWrapperThatHidesTheCollection()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Initialize<Track>(new List<Track>()))
            .Throws<ArgumentException>();

        await Assert
            .That(async () => await session.InitializeAsync<Track>(new List<Track>()))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task InitializeOfAnAddedEntitysCollectionDoesNothing()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        session.Add(album);
        await session.InitializeAsync(album.Tracks);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task EachCollectionOfAnEntityLoadsByItsOwnForeignKeyAndSelect()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(ReviewRow(Id(1), "Five stars", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        await Assert.That(album.Reviews.Count()).IsEqualTo(1);
        await Assert.That(album.Guests.Count()).IsEqualTo(0);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectReviewsOfAlbum);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(SelectGuestsOfAlbum);
    }

    [Test]
    public async Task InitializeOnADisposedSessionThrowsLazyInitializationExceptionAsReadingDoes()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Dispose();

        await Assert
            .That(() => session.Initialize(album.Tracks))
            .Throws<LazyInitializationException>();
    }

    [Test]
    public async Task InitializeAsyncOnADisposedSessionReturnsAFaultedTaskInsteadOfThrowing()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Dispose();

        var task = session.InitializeAsync(album.Tracks);

        await Assert.That(async () => await task).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task InitializeRefusesNullWithAnArgumentNullException()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();

        await Assert.That(() => session.Initialize<Track>(null!)).Throws<ArgumentNullException>();

        await Assert
            .That(async () => await session.InitializeAsync<Track>(null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task InitializingAsyncOnADiscardedSessionFaultsTheTaskInsteadOfThrowing()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        await using (var transaction = session.BeginTransaction())
        {
            await transaction.Rollback(SessionApi.Sync);
        }

        var pending = session.InitializeAsync(album.Tracks);

        await Assert.That(pending.IsFaulted).IsTrue();

        await Assert
            .That(async () => await pending)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }
}
