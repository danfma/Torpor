using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// The cascade pass of a flush over the fake database (ADR-0009, Decisions 4 to 7): persist, remove
/// and orphan deletion, the "set both sides" check, and the failure rules.
/// </summary>
public sealed class CollectionCascadeTests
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

    private static List<string> Sent(SessionScenario scenario) =>
        [.. scenario.Database.Commands.Select(command => command.Sql)];

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewParentAndItsNewChildrenFlushInOneFlushParentFirst(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(1), "So What"));
        session.Add(album);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
        await Assert.That(Writes(scenario)[1].ParameterText).EndsWith($"Guid:{AlbumId}");
    }

    [Test]
    public async Task AChildAddedByHandBeforeItsParentStillFlushesAfterIt()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        album.AddTrack(track);
        session.Add(track);
        session.Add(album);
        await session.FlushAsync();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberAddedToALoadedParentIsInserted(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        album.AddTrack(new Track(Id(2), "Freddie"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertTrack])).IsTrue();
    }

    [Test]
    public async Task AChildWithACollectionOfItsOwnCascadesInTheNextRound()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        album.AddTrack(track);
        track.AddCredit(new Credit(Id(2), "Miles"));
        session.Add(album);
        await session.FlushAsync();

        await Assert
            .That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack, InsertCredit]))
            .IsTrue();
    }

    [Test]
    public async Task AReplacedFieldIsWrappedAndItsMembersCascade()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var review = new Review(Id(1), "Great");

        review.PlaceOn(album);
        album.ReplaceReviews([review]);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertReview])).IsTrue();
        await Assert.That(album.Reviews.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task ACollectionThatCascadesNothingInsertsNothing()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddGuest(new Guest(Id(1), "Coltrane"));
        session.Add(album);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberThatDoesNotPointBackFailsTheFlushBeforeAnySqlNamingTheCollection(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrackToTheCollectionOnly(new Track(Id(1), "So What"));
        session.Add(album);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_tracks")
            .And.WithMessageContaining("Set both sides");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AMemberThatPointsAtAnotherParentFailsTheFlushNamingBothKeys()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        track.PlaceOnKey(OtherAlbumId);
        album.AddTrackToTheCollectionOnly(track);
        session.Add(album);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(OtherAlbumId.ToString())
            .And.WithMessageContaining(AlbumId.ToString());

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task ACascadePassThatFailsLeavesTheSessionUsableAndTheFixedMembershipFlushes()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        album.AddTrackToTheCollectionOnly(track);
        session.Add(album);

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();

        track.PlaceOn(album);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingALoadedParentLoadsItsCollectionsAndDeletesChildrenGrandchildrenThenTheParent(
        SessionApi api
    )
    {
        var scenario = Open();
        var credit = Id(3);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsRow([("id", credit), ("name", "Miles"), ("track_id", Id(1))]);

        await using var session = scenario.Factory.OpenSession();
        var album = await session.Get<Album, Guid>(api, AlbumId);

        session.Delete(album!);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([DeleteCredit, DeleteTrack, DeleteAlbum]))
            .IsTrue();

        await Assert.That(Sent(scenario)).Contains(SelectTracksOfAlbum);
        await Assert.That(Sent(scenario)).Contains(SelectCreditsOfTrack);
        await Assert.That(Sent(scenario)).DoesNotContain(SelectGuestsOfAlbum);
    }

    [Test]
    public async Task DeletingAParentWhoseCollectionsAreLoadedLoadsNothingMore()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        _ = album.Reviews.Count();
        session.Delete(album);
        session.Flush();

        await Assert.That(Sent(scenario)).Count().IsEqualTo(4);
        await Assert.That(Written(scenario).SequenceEqual([DeleteAlbum])).IsTrue();
    }

    [Test]
    public async Task DeletingANewParentBeforeTheFlushCancelsItsChildrensInserts()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(1), "So What"));
        session.Add(album);
        session.Delete(album);
        session.Flush();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AddingTheParentAgainAfterDeletingItCancelsTheCascade()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Delete(album);
        session.Add(album);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAMemberOfADeleteOrphansCollectionDeletesOnlyThatRow(SessionApi api)
    {
        var scenario = Open();
        var removed = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        scenario.Database.ReturnsRows(
            TrackRow(removed, "So What", AlbumId),
            [Values(Id(2), "Freddie", AlbumId)]
        );

        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.RemoveTrack(album.Tracks.Single(track => track.Id == removed));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{removed}");

        // The orphan is settled: another flush sends nothing.
        await session.Flush(api);

        await Assert.That(Written(scenario)).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ClearingADeleteOrphansCollectionDeletesAllItsRows()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "So What", AlbumId),
            [Values(Id(2), "Freddie", AlbumId)]
        );

        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.ClearTracks();
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([DeleteTrack, DeleteTrack])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAMemberTheSessionNeverInsertedFromADeleteOrphansOnlyCollectionDeletesNothing(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;
        var pin = new Pin(Id(1), "never added to the session");

        // Loaded, so the flush after the Attach snapshots the pin; no Persist: the session never tracked it.
        await Assert.That(pinboard.Pins).IsEmpty();
        pinboard.Attach(pin);
        await session.Flush(api);
        pinboard.Detach(pin);
        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task ReAddingARemovedMemberKeepsItsRow()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        album.RemoveTrack(track);
        album.AddTrack(track);
        session.Flush();

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task ReplacingTheFieldOfADeleteOrphansCollectionThrows()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        album.ReplaceTracks(new List<Track>());

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_tracks")
            .And.WithMessageContaining("replaced");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task RemovingAMemberFromACollectionWithoutOrphanDeletionKeepsTheRow()
    {
        var scenario = Open();
        var review = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow([("id", review), ("text", "Great"), ("album_id", AlbumId)]);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.RemoveReview(album.Reviews.Single());
        session.Flush();

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task ADeletedChildStillInAModifiedCascadingCollectionThrowsNamingIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        album.AddTrack(new Track(Id(2), "Freddie"));
        session.Delete(track);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Track")
            .And.WithMessageContaining("_tracks");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task AListSharedByTwoParentsThrowsAtTheFlush()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var first = new Album(AlbumId, "Kind");
        var second = new Album(OtherAlbumId, "Blue");

        first.AddTrack(new Track(Id(1), "So What"));
        session.Add(first);
        session.Add(second);
        first.ShareTracksWith(second);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must not be shared");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task TheUnreadCollectionOfALoadedParentSharedWithAnotherLoadedParentThrowsAtTheFlush()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(AlbumRow(OtherAlbumId, "Blue"));

        await using var session = scenario.Factory.OpenSession();
        var first = session.Get<Album, Guid>(AlbumId)!;
        var second = session.Get<Album, Guid>(OtherAlbumId)!;

        // The second album's field now holds the first's unmodified, unread bag: a clean bag, but
        // not its own, so the flush must still refuse it.
        first.ShareTracksWith(second);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must not be shared");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task TheUnreadBagOfADisposedSessionPutBackOnALoadedParentIsReboundByTheFlush()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        var first = scenario.Factory.OpenSession();
        var album = first.Get<Album, Guid>(AlbumId)!;
        var foreign = album.TrackList;

        first.Dispose();

        await using var session = scenario.Factory.OpenSession();

        session.Add(album);
        session.Flush();

        // Loaded in this session now; its field gets the bag of the disposed session back: clean and
        // unread, but not this session's, so the flush must rebind it before anything reads it.
        album.ReplaceTracks(foreign);
        session.Flush();
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await Assert.That(album.Tracks.Count()).IsEqualTo(1);
    }

    [Test]
    public async Task TheUnreadCollectionOfALoadedParentReplacedByAPlainListThrowsAtTheFlush()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.ReplaceTracks(new List<Track>());

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_tracks")
            .And.WithMessageContaining("replaced");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushKeepsTheCascadedWritesPendingAndTheRetryWritesEachOnce(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(1), "So What"));
        session.Add(album);

        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("duplicate key", "23505")
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("duplicate key");

        await session.Flush(api);

        await Assert.That(Written(scenario).Count(sql => sql == InsertTrack)).IsEqualTo(1);
        await Assert.That(Written(scenario)[^1]).IsEqualTo(InsertTrack);
    }

    [Test]
    public async Task AnOrphanTheFailedFlushDeletedAndTheUserPutsBackIsStillADeletedMemberOnTheRetry()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        album.RemoveTrack(track);

        scenario.Database.FailsCommand(
            successes: 0,
            failure: new FakeDbException("deadlock", "40P01")
        );

        await Assert.That(() => session.Flush()).Throws<FakeDbException>();

        // Documented limit (ADR-0009, Decision 5): the pass cannot tell the orphan it deleted from a
        // child the user deleted, so the member that reappears must be re-added with session.Add.
        album.AddTrack(track);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Track")
            .And.WithMessageContaining("_tracks");
    }

    [Test]
    public async Task AnInstanceTheSessionNeverSawThatIsDeletedThenAddedIsWrappedAndItsMembersCascade()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddTrack(new Track(Id(1), "So What"));
        session.Delete(album);
        session.Add(album);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    public async Task AnAlteredOwnerIdFailsTheDeleteFlushBeforeItCascadesToAnotherOwnersChildren()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "Of another album", OtherAlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Delete(album);
        album.ChangeIdTo(OtherAlbumId);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("altered");

        // Only the get of the album: no select of the children of the identifier it was altered to.
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingANewParentCancelsTheInsertsOfChildrenAndGrandchildrenAddedByHand(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");
        var credit = new Credit(Id(2), "Miles");

        album.AddTrack(track);
        track.AddCredit(credit);
        session.Add(album);
        session.Add(track);
        session.Add(credit);
        session.Delete(album);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AMemberAddedToAnUninitializedCollectionWithoutPersistIsStillThereWhenItLoads()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Evening"));

        scenario.Database.ReturnsRow([
            ("id", Id(1)),
            ("text", "Stored"),
            ("playlist_id", PlaylistId),
        ]);

        await using var session = scenario.Factory.OpenSession();
        var playlist = session.Get<Playlist, Guid>(PlaylistId)!;

        playlist.AddEntry(new Entry(Id(2), "Queued"));
        session.Flush();

        await Assert.That(playlist.Entries.Select(entry => entry.Text)).Contains("Queued");
        await Assert.That(playlist.Entries).Count().IsEqualTo(2);
    }

    [Test]
    public async Task AMemberAddedToAnUninitializedCollectionThatCascadesNothingIsStillThereWhenItLoads()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.AddGuest(new Guest(Id(1), "Coltrane"));
        session.Flush();

        await Assert.That(album.Guests).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentDoesNotDeleteAQueuedMemberThatWasNeverInserted(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.AddReview(new Review(Id(1), "Never inserted"));
        session.Delete(album);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeleteAlbum])).IsTrue();
    }

    [Test]
    public async Task DeletingAParentWhoseDeleteOrphansFieldWasReplacedThrowsAsAFlushWould()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = new Track(Id(1), "So What");

        track.PlaceOn(album);
        album.ReplaceTracks([track]);
        session.Delete(album);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("replaced");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    public async Task DeletingAParentWhoseCollectionIsSharedWithAnotherThrowsWithoutLoadingIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(AlbumRow(OtherAlbumId, "Blue"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var first = session.Get<Album, Guid>(AlbumId)!;
        var second = session.Get<Album, Guid>(OtherAlbumId)!;

        first.ShareTracksWith(second);
        session.Delete(second);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must not be shared");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ARemovedAndReAddedMemberLeavesNoStaleChangeForALaterDeleteOfThatMember()
    {
        var scenario = Open();
        var removed = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(removed, "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        album.RemoveTrack(track);
        album.AddTrack(track);
        _ = session.CreateSQLQuery($"UPDATE audit SET touched = 1").ExecuteUpdate();

        session.Delete(track);
        session.Flush();

        await Assert.That(Written(scenario).Last()).IsEqualTo(DeleteTrack);
    }

    [Test]
    public async Task AMemberOfACollectionThatCascadesNothingMustPointBackToo()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");

        album.AddGuestToTheCollectionOnly(new Guest(Id(1), "Coltrane"));
        session.Add(album);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_guests")
            .And.WithMessageContaining("Set both sides");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AnAddThatFailsLeavesTheEntityUntracked()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var first = new Album(AlbumId, "Kind");
        var second = new Album(OtherAlbumId, "Blue");

        first.AddTrack(new Track(Id(1), "So What"));
        session.Add(first);
        first.ShareTracksWith(second);

        await Assert
            .That(() => session.Add(second))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must not be shared");

        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    public async Task ADeleteThatFailsLeavesTheEntityUntracked()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var first = new Album(AlbumId, "Kind");
        var second = new Album(OtherAlbumId, "Blue");

        first.AddTrack(new Track(Id(1), "So What"));
        session.Add(first);
        first.ShareTracksWith(second);

        await Assert
            .That(() => session.Delete(second))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must not be shared");

        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    public async Task ReplacingTheFieldOfANewParentThatDeletesOrphansWrapsTheNewList()
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        session.Add(album);
        track.PlaceOn(album);
        album.ReplaceTracks([track]);
        session.Flush();

        await Assert.That(Written(scenario).SequenceEqual([InsertAlbum, InsertTrack])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberInsertedByTheApplicationDoesNotComeBackFromAnUnloadedDeleteOrphansQueueAfterDelete(
        SessionApi api
    )
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = (await session.Get<Pinboard, Guid>(api, PinboardId))!;

        pinboard.Attach(pin);
        session.Add(pin);
        await session.Flush(api);

        session.Delete(pin);
        await session.Flush(api);

        await session.Initialize(api, pinboard.Pins);

        await Assert.That(pinboard.Pins).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberInsertedByTheApplicationDoesNotComeBackFromAnUnloadedDeleteOrphansQueueAfterMove(
        SessionApi api
    )
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsRow(PinboardRow(OtherPinboardId, "Side"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var first = (await session.Get<Pinboard, Guid>(api, PinboardId))!;
        var second = (await session.Get<Pinboard, Guid>(api, OtherPinboardId))!;

        first.Attach(pin);
        session.Add(pin);
        await session.Flush(api);

        pin.PlaceOn(second);
        await session.Flush(api);

        await session.Initialize(api, first.Pins);

        await Assert.That(first.Pins).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberInsertedByTheApplicationDoesNotComeBackFromAnUnloadedNonCascadingQueueAfterDelete(
        SessionApi api
    )
    {
        var scenario = Open();
        var guest = new Guest(Id(1), "Coltrane");

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;

        album.AddGuest(guest);
        session.Add(guest);
        await session.Flush(api);

        session.Delete(guest);
        await session.Flush(api);

        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).IsEmpty();
    }

    [Test]
    public async Task AMemberQueuedOnAnUnloadedCollectionAndAddedInALaterFlushDoesNotComeBackAfterDelete()
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;

        // First flush writes nothing: pin stays queued, and the bag becomes unmodified.
        pinboard.Attach(pin);
        session.Flush();

        // Second flush inserts pin while the bag itself is unmodified.
        session.Add(pin);
        session.Flush();

        session.Delete(pin);
        session.Flush();
        session.Initialize(pinboard.Pins);

        await Assert.That(pinboard.Pins).IsEmpty();
    }

    [Test]
    public async Task AMemberQueuedOnAReadOnlyOwnersUnloadedCollectionAndAddedInALaterFlushDoesNotComeBackAfterDelete()
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;

        pinboard.Attach(pin);
        session.Flush();

        session.SetReadOnly(pinboard, true);
        session.Add(pin);
        session.Flush();

        session.Delete(pin);
        session.Flush();
        session.Initialize(pinboard.Pins);

        await Assert.That(pinboard.Pins).IsEmpty();
    }

    [Test]
    public async Task DroppingTrackedMembersFromAnUnloadedQueueKeepsUntrackedAdditionsUntilLoad()
    {
        var scenario = Open();
        var inserted = new Pin(Id(1), "Inserted");
        var untracked = new Pin(Id(2), "Untracked");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;

        pinboard.Attach(inserted);
        pinboard.Attach(untracked);
        session.Add(inserted);
        session.Flush();

        session.Delete(inserted);
        session.Flush();
        session.Initialize(pinboard.Pins);

        await Assert.That(pinboard.Pins).Count().IsEqualTo(1);
        await Assert.That(pinboard.Pins.Single()).IsSameReferenceAs(untracked);
    }

    [Test]
    public async Task AFailedFlushKeepsAMemberInTheQueueOfAnUnloadedCollection()
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;

        pinboard.Attach(pin);
        session.Add(pin);
        scenario.Database.FailsCommand(0, new FakeDbException("duplicate key", "23505"));

        await Assert.That(() => session.Flush()).Throws<FakeDbException>();

        session.Initialize(pinboard.Pins);

        await Assert.That(pinboard.Pins).Count().IsEqualTo(1);
        await Assert.That(pinboard.Pins.Single()).IsSameReferenceAs(pin);
    }

    [Test]
    public async Task EvictingASelfInsertedMemberDoesNotDuplicateItWhenItsUnloadedCollectionLoads()
    {
        var scenario = Open();
        var pin = new Pin(Id(1), "Pinned");

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsRow(PinRow(pin.Id, pin.Label, PinboardId));

        await using var session = scenario.Factory.OpenSession();
        var pinboard = session.Get<Pinboard, Guid>(PinboardId)!;

        pinboard.Attach(pin);
        session.Add(pin);
        session.Flush();

        session.Evict(pin);
        session.Initialize(pinboard.Pins);

        await Assert.That(pinboard.Pins).Count().IsEqualTo(1);
        await Assert.That(pinboard.Pins.Single()).IsNotSameReferenceAs(pin);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAMemberQueuedInTheSameFlushDropsItFromAnUnloadedDeleteOrphansCollection(
        SessionApi api
    )
    {
        var scenario = Open();
        var pinId = Id(1);

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));

        await using var session = scenario.Factory.OpenSession();
        var pinboard = (await session.Get<Pinboard, Guid>(api, PinboardId))!;
        var pin = (await session.Get<Pin, Guid>(api, pinId))!;

        pinboard.Attach(pin);
        session.Delete(pin);
        await session.Flush(api);

        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);
        await session.Initialize(api, pinboard.Pins);

        await Assert.That(Written(scenario).SequenceEqual([DeletePin])).IsTrue();
        await Assert.That(pinboard.Pins).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAMemberQueuedInTheSameFlushDropsItFromAnUnloadedCascadeNoneCollection(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuest(guest);
        session.Delete(guest);
        await session.Flush(api);

        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushKeepsAMemberDeletedInTheSameFlushInTheQueue(SessionApi api)
    {
        var scenario = Open();
        var pinId = Id(1);

        scenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        scenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));

        await using var session = scenario.Factory.OpenSession();
        var pinboard = (await session.Get<Pinboard, Guid>(api, PinboardId))!;
        var pin = (await session.Get<Pin, Guid>(api, pinId))!;

        pinboard.Attach(pin);
        session.Delete(pin);

        scenario.Database.FailsCommand(
            successes: 0,
            failure: new FakeDbException("lock timeout", "55P03")
        );

        await Assert.That(async () => await session.Flush(api)).Throws<FakeDbException>();

        scenario.Database.ReturnsNoRow(AlbumScenario.PinColumns);
        await session.Initialize(api, pinboard.Pins);

        await Assert.That(pinboard.Pins.SequenceEqual([pin])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedOnAReadOnlyOwnerWithPersistDoesNotDuplicateItOnLoad(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        session.SetReadOnly(playlist, true);
        playlist.AddBookmark(mark);
        session.SetReadOnly(playlist, false);
        session.Evict(mark);
        await session.Flush(api);

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedOnAReadOnlyOwnerWithPersistDoesNotInsertItOnALaterFlush(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        session.SetReadOnly(playlist, true);
        playlist.AddBookmark(mark);
        session.SetReadOnly(playlist, false);
        session.Evict(mark);
        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();

        playlist.AddBookmark(new Bookmark(Id(2), "New"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertBookmark])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedWithoutPersistDoesNotDuplicateItOnFlushThenLoad(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuest(guest);
        session.Evict(guest);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        await session.Initialize(api, album.Guests);

        await Assert.That(Written(scenario)).IsEmpty();
        await Assert.That(album.Guests).Count().IsEqualTo(1);
        await Assert.That(album.Guests.Single()).IsNotSameReferenceAs(guest);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedWithoutPersistDoesNotDuplicateItOnImmediateLoad(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuest(guest);
        session.Evict(guest);

        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).Count().IsEqualTo(1);
        await Assert.That(album.Guests.Single()).IsNotSameReferenceAs(guest);

        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedOnDeleteOrphansDoesNotDuplicateItWithOrWithoutFlush(
        SessionApi api
    )
    {
        var firstScenario = Open();
        var pinId = Id(1);

        firstScenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        firstScenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));

        await using (var session = firstScenario.Factory.OpenSession())
        {
            var pinboard = (await session.Get<Pinboard, Guid>(api, PinboardId))!;
            var pin = (await session.Get<Pin, Guid>(api, pinId))!;

            pinboard.Attach(pin);
            session.Evict(pin);

            firstScenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));
            await session.Initialize(api, pinboard.Pins);

            await Assert.That(pinboard.Pins).Count().IsEqualTo(1);
            await Assert.That(pinboard.Pins.Single()).IsNotSameReferenceAs(pin);
            await Assert.That(Written(firstScenario)).IsEmpty();
        }

        var secondScenario = Open();

        secondScenario.Database.ReturnsRow(PinboardRow(PinboardId, "Wall"));
        secondScenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));

        await using (var session = secondScenario.Factory.OpenSession())
        {
            var pinboard = (await session.Get<Pinboard, Guid>(api, PinboardId))!;
            var pin = (await session.Get<Pin, Guid>(api, pinId))!;

            pinboard.Attach(pin);
            session.Evict(pin);
            await session.Flush(api);

            secondScenario.Database.ReturnsRow(PinRow(pinId, "Pinned", PinboardId));
            await session.Initialize(api, pinboard.Pins);

            await Assert.That(Written(secondScenario)).IsEmpty();
            await Assert.That(pinboard.Pins).Count().IsEqualTo(1);
            await Assert.That(pinboard.Pins.Single()).IsNotSameReferenceAs(pin);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedWithPersistDoesNotDuplicateItOnImmediateLoad(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Evict(mark);

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);

        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedWithPersistLeavesSessionCleanAndWritesNothingOnFlush(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Evict(mark);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedWithPersistAndAddingANewMemberWritesOnlyTheNewMember(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);
        var addedId = Id(2);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Evict(mark);
        playlist.AddBookmark(new Bookmark(addedId, "New"));
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert
            .That(writes.Select(command => command.Sql).SequenceEqual([InsertBookmark]))
            .IsTrue();

        await Assert.That(writes[0].ParameterText).Contains($"Guid:{addedId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedOnAReadOnlyOwnerWithPersistWithoutFlushDropsItOnLoadAndFlush(
        SessionApi api
    )
    {
        var loadScenario = Open();
        var markId = Id(1);

        loadScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        loadScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = loadScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            session.SetReadOnly(playlist, true);
            playlist.AddBookmark(mark);
            session.SetReadOnly(playlist, false);
            session.Evict(mark);

            loadScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
            await session.Initialize(api, playlist.Bookmarks);

            await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
            await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
            await Assert.That(Written(loadScenario)).IsEmpty();
        }

        var flushScenario = Open();
        var addedId = Id(2);

        flushScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        flushScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = flushScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            session.SetReadOnly(playlist, true);
            playlist.AddBookmark(mark);
            session.SetReadOnly(playlist, false);
            session.Evict(mark);
            playlist.AddBookmark(new Bookmark(addedId, "New"));
            await session.Flush(api);

            var writes = Writes(flushScenario);

            await Assert
                .That(writes.Select(command => command.Sql).SequenceEqual([InsertBookmark]))
                .IsTrue();

            await Assert.That(writes[0].ParameterText).Contains($"Guid:{addedId}");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ExplicitlyReAddingAnEvictedLoadedMemberToAnUnloadedPersistBagInsertsIt(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Evict(mark);
        playlist.AddBookmark(mark);

        await Assert.That(session.IsDirty()).IsTrue();

        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertBookmark])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberBeforeReadOnlyPromotionDropsItAndAllowsExplicitReAdd(
        SessionApi api
    )
    {
        var dropScenario = Open();
        var markId = Id(1);

        dropScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        dropScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = dropScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            session.SetReadOnly(playlist, true);
            playlist.AddBookmark(mark);
            session.Evict(mark);
            session.SetReadOnly(playlist, false);

            await Assert.That(session.IsDirty()).IsFalse();

            await session.Flush(api);

            dropScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
            await session.Initialize(api, playlist.Bookmarks);

            await Assert.That(Written(dropScenario)).IsEmpty();
            await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
            await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
        }

        var reAddScenario = Open();

        reAddScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        reAddScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = reAddScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            session.SetReadOnly(playlist, true);
            playlist.AddBookmark(mark);
            session.Evict(mark);
            session.SetReadOnly(playlist, false);
            playlist.AddBookmark(mark);

            await Assert.That(session.IsDirty()).IsTrue();

            await session.Flush(api);

            await Assert.That(Written(reAddScenario).SequenceEqual([InsertBookmark])).IsTrue();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingOrAddingAnEvictedMemberAfterQueuingOnAnUnloadedPersistBagLeavesTheBagUnaffected(
        SessionApi api
    )
    {
        var deleteScenario = Open();
        var markId = Id(1);

        deleteScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        deleteScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = deleteScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            playlist.AddBookmark(mark);
            session.Evict(mark);
            session.Delete(mark);
            await session.Flush(api);

            deleteScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
            await session.Initialize(api, playlist.Bookmarks);

            await Assert.That(Written(deleteScenario).SequenceEqual([DeleteBookmark])).IsTrue();
            await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
            await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
        }

        var addScenario = Open();

        addScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        addScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using (var session = addScenario.Factory.OpenSession())
        {
            var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
            var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

            playlist.AddBookmark(mark);
            session.Evict(mark);
            session.Add(mark);
            await session.Flush(api);

            addScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
            await session.Initialize(api, playlist.Bookmarks);

            await Assert.That(Written(addScenario).SequenceEqual([InsertBookmark])).IsTrue();
            await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
            await Assert.That(playlist.Bookmarks.Single()).IsSameReferenceAs(mark);
        }
    }

    [Test]
    public async Task EvictingAQueuedLoadedMemberReleasesItForCollectionWhileTheOwnerStaysTracked()
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = session.Get<Playlist, Guid>(PlaylistId)!;
        var reference = QueueAndEvictLoadedBookmark(session, playlist, markId);

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
        await Assert.That(session.Contains(playlist)).IsTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference QueueAndEvictLoadedBookmark(
        ISession session,
        Playlist playlist,
        Guid markId
    )
    {
        var mark = session.Get<Bookmark, Guid>(markId)!;

        playlist.AddBookmark(mark);
        session.Evict(mark);

        return new WeakReference(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberFromAnUnseenDeletesDomainListPreservesItOnCancelDelete(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;
        var playlist = new Playlist(PlaylistId, "Late night");

        playlist.AddBookmark(mark);
        session.Delete(playlist);
        session.Evict(mark);
        session.Add(playlist);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsSameReferenceAs(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberAfterCancellingDeleteOfALoadedOwnerDropsIt(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        session.Delete(playlist);
        playlist.AddBookmark(mark);
        session.Add(playlist);
        session.Evict(mark);

        await Assert.That(session.IsDirty()).IsFalse();

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);

        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAMemberQueuedAfterEvictingAndReAddingAnOwnerWithPersistDropsIt(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Evict(playlist);
        session.Add(playlist);
        session.Evict(mark);

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);

        await session.Flush(api);

        await Assert
            .That(
                Written(scenario)
                    .SequenceEqual(["INSERT INTO \"playlists\" (\"id\", \"name\") VALUES ($1, $2)"])
            )
            .IsTrue();
    }

    [Test]
    public async Task EvictingOwnerAfterReplacingAnUnloadedQueuedBagReleasesTheReplacedBag()
    {
        var scenario = Open();
        var trackId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var reference = QueueReplaceAndEvictOwner(session, album, trackId);

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference QueueReplaceAndEvictOwner(
        ISession session,
        Album album,
        Guid trackId
    )
    {
        var track = session.Get<Track, Guid>(trackId)!;

        album.AddTrack(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        session.Evict(album);

        return new WeakReference(replaced);
    }

    [Test]
    public async Task DeletingAnOwnerWithoutCascadeRemoveReleasesItsQueuedBagOnFlush()
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var (reference, guest) = QueueDeleteOwnerAndFlush(session, guestId);

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
        await Assert.That(session.Contains(guest)).IsTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Guest Guest) QueueDeleteOwnerAndFlush(
        ISession session,
        Guid guestId
    )
    {
        var album = session.Get<Album, Guid>(AlbumId)!;
        var guest = session.Get<Guest, Guid>(guestId)!;

        album.AddGuestToTheCollectionOnly(guest);
        session.Delete(album);
        session.Flush();

        return (new WeakReference(album), guest);
    }

    [Test]
    public async Task CancellingANewOwnerWithAnUnloadedReboundBagReleasesItsQueuedOwner()
    {
        var firstScenario = Open();
        var secondScenario = Open();
        var guestId = Id(1);

        firstScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        secondScenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));

        using var first = firstScenario.Factory.OpenSession();

        await using var second = secondScenario.Factory.OpenSession();
        var (reference, guest) = RebindCancelAndDropOwner(first, second, guestId);

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
        await Assert.That(second.Contains(guest)).IsTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Guest Guest) RebindCancelAndDropOwner(
        ISession first,
        ISession second,
        Guid guestId
    )
    {
        var album = first.Get<Album, Guid>(AlbumId)!;

        first.Clear();
        first.Dispose();

        var guest = second.Get<Guest, Guid>(guestId)!;

        second.Add(album);
        album.AddGuestToTheCollectionOnly(guest);
        second.Delete(album);

        return (new WeakReference(album), guest);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingANewOwnerThenReAddingItAndEvictingAMemberRemovesItFromTheQueue(
        SessionApi api
    )
    {
        var firstScenario = Open();
        var secondScenario = Open();
        var markId = Id(1);

        firstScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        secondScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        using var first = firstScenario.Factory.OpenSession();
        var playlist = (await first.Get<Playlist, Guid>(api, PlaylistId))!;

        first.Dispose();

        await using var second = secondScenario.Factory.OpenSession();
        var mark = (await second.Get<Bookmark, Guid>(api, markId))!;

        second.Add(playlist);
        playlist.AddBookmark(mark);
        second.Delete(playlist);
        second.Add(playlist);
        second.Evict(mark);

        secondScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await second.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);

        await second.Flush(api);

        await Assert
            .That(
                Written(secondScenario)
                    .SequenceEqual(["INSERT INTO \"playlists\" (\"id\", \"name\") VALUES ($1, $2)"])
            )
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnOwnerWithoutCascadeRemoveThenFlushingReAddingAndEvictingAMemberRemovesIt(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuestToTheCollectionOnly(guest);
        session.Delete(album);
        await session.Flush(api);

        session.Add(album);
        session.Evict(guest);

        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).Count().IsEqualTo(1);
        await Assert.That(album.Guests.Single()).IsNotSameReferenceAs(guest);
    }

    [Test]
    public async Task CancellingANewOwnerWithAReplacedUnloadedQueuedBagReleasesIt()
    {
        var firstScenario = Open();
        var secondScenario = Open();
        var trackId = Id(1);

        firstScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        secondScenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));

        using var first = firstScenario.Factory.OpenSession();

        await using var second = secondScenario.Factory.OpenSession();
        var reference = RebindReplaceAndCancelNewOwner(first, second, trackId);

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RebindReplaceAndCancelNewOwner(
        ISession first,
        ISession second,
        Guid trackId
    )
    {
        var album = first.Get<Album, Guid>(AlbumId)!;

        first.Clear();
        first.Dispose();

        var track = second.Get<Track, Guid>(trackId)!;

        second.Add(album);
        album.AddTrackToTheCollectionOnly(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        second.Delete(album);

        return new WeakReference(replaced);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnOwnerWithAQueuedRowBagKeepsQueuedMemberWithoutThrowingEvicted(
        SessionApi api
    )
    {
        var withRowScenario = Open();
        var guestId = Id(1);

        withRowScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        withRowScenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        withRowScenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        withRowScenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var withRowSession = withRowScenario.Factory.OpenSession();
        var withRowAlbum = (await withRowSession.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await withRowSession.Get<Guest, Guid>(api, guestId))!;

        withRowAlbum.AddGuestToTheCollectionOnly(guest);
        withRowSession.Delete(withRowAlbum);
        await withRowSession.Flush(api);

        withRowScenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        await withRowSession.Initialize(api, withRowAlbum.Guests);

        await Assert.That(withRowAlbum.Guests).Count().IsEqualTo(1);
        await Assert.That(withRowAlbum.Guests.Single()).IsSameReferenceAs(guest);

        var emptyScenario = Open();

        emptyScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        emptyScenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        emptyScenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var emptySession = emptyScenario.Factory.OpenSession();
        var emptyAlbum = (await emptySession.Get<Album, Guid>(api, AlbumId))!;

        emptySession.Delete(emptyAlbum);
        await emptySession.Flush(api);

        emptyScenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        await emptySession.Initialize(api, emptyAlbum.Guests);

        await Assert.That(emptyAlbum.Guests).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnOwnerWhoseFieldWasReassignedToAnotherSessionsBagLeavesTheOtherSessionRegistered(
        SessionApi api
    )
    {
        var originScenario = Open();
        var firstScenario = Open();
        var secondScenario = Open();
        var firstTrackId = Id(1);
        var secondTrackId = Id(2);

        originScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        secondScenario.Database.ReturnsRow(TrackRow(secondTrackId, "Freddie", AlbumId));
        firstScenario.Database.ReturnsRow(TrackRow(firstTrackId, "So What", AlbumId));

        using var origin = originScenario.Factory.OpenSession();
        var album = (await origin.Get<Album, Guid>(api, AlbumId))!;

        origin.Dispose();

        await using var second = secondScenario.Factory.OpenSession();
        await using var first = firstScenario.Factory.OpenSession();
        var secondTrack = (await second.Get<Track, Guid>(api, secondTrackId))!;
        var firstTrack = (await first.Get<Track, Guid>(api, firstTrackId))!;

        // Populate second's queue registry before first rebinds album.Tracks.
        second.Add(album);
        album.AddTrackToTheCollectionOnly(secondTrack);

        first.Add(album);
        album.AddTrackToTheCollectionOnly(firstTrack);

        // Deleting the New owner in second forgets it while keeping a non-empty registry,
        // and must not affect first's bag in first's registry.
        second.Delete(album);
        first.Evict(firstTrack);

        firstScenario.Database.ReturnsRow(TrackRow(firstTrackId, "So What", AlbumId));
        await first.Initialize(api, album.Tracks);

        await Assert.That(album.Tracks).Count().IsEqualTo(2);
        await Assert
            .That(album.Tracks.Single(track => track.Id == firstTrackId))
            .IsNotSameReferenceAs(firstTrack);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingOwnerFlushingEvictingGuestAndLoadingCollectionDoesNotDuplicateIt(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuestToTheCollectionOnly(guest);
        session.Delete(album);
        await session.Flush(api);

        session.Evict(guest);

        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        var freshGuest = (await session.Get<Guest, Guid>(api, guestId))!;

        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).Count().IsEqualTo(1);
        await Assert.That(album.Guests.Single()).IsSameReferenceAs(freshGuest);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingPlaylistFlushingEvictingBookmarkAndReAddingDoesNotReInsertBookmark(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        scenario.Database.ReturnsNoRow(AlbumScenario.EntryColumns);

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Delete(playlist);
        await session.Flush(api);

        session.Evict(mark);
        session.Add(playlist);
        await session.Flush(api);

        await Assert
            .That(
                Written(scenario)
                    .SequenceEqual([
                        DeletePlaylist,
                        "INSERT INTO \"playlists\" (\"id\", \"name\") VALUES ($1, $2)",
                    ])
            )
            .IsTrue();

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CancellingNewOwnerThenDeletingUnseenEvictingMemberAndCancellingDoesNotDuplicate(
        SessionApi api
    )
    {
        var originScenario = Open();
        var scenario = Open();
        var markId = Id(1);

        originScenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));

        using var origin = originScenario.Factory.OpenSession();
        var playlist = (await origin.Get<Playlist, Guid>(api, PlaylistId))!;

        origin.Dispose();

        await using var session = scenario.Factory.OpenSession();
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        session.Add(playlist);
        playlist.AddBookmark(mark);
        session.Delete(playlist);

        // Second delete treats playlist as unseen and reuses the untracked bag via Reuse.
        session.Delete(playlist);
        session.Evict(mark);
        session.Add(playlist);

        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsNotSameReferenceAs(mark);
    }

    [Test]
    public async Task AddingLoadedMemberToReplacedBagOfCancelledNewOwnerRegistersOnlyWeakly()
    {
        var originScenario = Open();
        var secondScenario = Open();
        var trackId = Id(1);
        var otherTrackId = Id(2);

        originScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        secondScenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));
        secondScenario.Database.ReturnsRow(TrackRow(otherTrackId, "Freddie", AlbumId));

        using var origin = originScenario.Factory.OpenSession();

        await using var second = secondScenario.Factory.OpenSession();

        var (reference, otherTrack) = CancelReplaceAndQueueAfterUntrack(
            origin,
            second,
            trackId,
            otherTrackId
        );

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        await Assert.That(reference.IsAlive).IsFalse();
        await Assert.That(second.Contains(otherTrack)).IsTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Track OtherTrack) CancelReplaceAndQueueAfterUntrack(
        ISession origin,
        ISession second,
        Guid trackId,
        Guid otherTrackId
    )
    {
        var album = origin.Get<Album, Guid>(AlbumId)!;

        origin.Clear();
        origin.Dispose();

        var track = second.Get<Track, Guid>(trackId)!;
        var otherTrack = second.Get<Track, Guid>(otherTrackId)!;

        second.Add(album);
        album.AddTrackToTheCollectionOnly(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        second.Delete(album);

        // Adding a loaded member after the New owner was forgotten registers only weakly,
        // so GC still collects the owner and replaced bag.
        replaced.Add(otherTrack);

        return (new WeakReference(album), otherTrack);
    }

    [Test]
    public async Task ClearingSessionDetachesAReplacedUnloadedBagStillHeldByTheCaller()
    {
        var scenario = Open();
        var trackId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = session.Get<Track, Guid>(trackId)!;

        album.AddTrack(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        session.Clear();

        Assert.Throws<LazyInitializationException>(() => _ = replaced.Count);
    }

    [Test]
    public async Task EvictingOwnerDetachesAReplacedUnloadedBagStillHeldByTheCaller()
    {
        var scenario = Open();
        var trackId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = session.Get<Track, Guid>(trackId)!;

        album.AddTrack(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        session.Evict(album);

        Assert.Throws<LazyInitializationException>(() => _ = replaced.Count);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LiveCancelDeletePromotingQueuedRemovedMemberToNewKeepsItOnInitialize(
        SessionApi api
    )
    {
        var originScenario = Open();
        var scenario = Open();
        var markId = Id(1);

        originScenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));

        using var origin = originScenario.Factory.OpenSession();
        var mark = (await origin.Get<Bookmark, Guid>(api, markId))!;

        origin.Dispose();

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;

        session.Delete(mark);
        playlist.AddBookmark(mark);
        session.Add(mark);

        scenario.Database.ReturnsNoRow(AlbumScenario.BookmarkColumns);
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).Count().IsEqualTo(1);
        await Assert.That(playlist.Bookmarks.Single()).IsSameReferenceAs(mark);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingOwnerFlushingEvictingMemberThenReAddingBothDoesNotKeepMemberQueued(
        SessionApi api
    )
    {
        var scenario = Open();
        var markId = Id(1);

        scenario.Database.ReturnsRow(PlaylistRow(PlaylistId, "Late night"));
        scenario.Database.ReturnsRow(BookmarkRow(markId, "Marked", PlaylistId));
        scenario.Database.ReturnsNoRow(AlbumScenario.EntryColumns);

        await using var session = scenario.Factory.OpenSession();
        var playlist = (await session.Get<Playlist, Guid>(api, PlaylistId))!;
        var mark = (await session.Get<Bookmark, Guid>(api, markId))!;

        playlist.AddBookmark(mark);
        session.Delete(playlist);
        await session.Flush(api);

        session.Evict(mark);
        session.Add(mark);
        session.Add(playlist);

        scenario.Database.ReturnsNoRow(AlbumScenario.BookmarkColumns);
        await session.Initialize(api, playlist.Bookmarks);

        await Assert.That(playlist.Bookmarks).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingOwnerAndQueuedGuestInSameFlushRemovesGuestFromUnloadedBag(
        SessionApi api
    )
    {
        var scenario = Open();
        var guestId = Id(1);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(GuestRow(guestId, "Coltrane", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = (await session.Get<Album, Guid>(api, AlbumId))!;
        var guest = (await session.Get<Guest, Guid>(api, guestId))!;

        album.AddGuestToTheCollectionOnly(guest);
        session.Delete(album);
        session.Delete(guest);
        await session.Flush(api);

        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        await session.Initialize(api, album.Guests);

        await Assert.That(album.Guests).IsEmpty();
    }

    [Test]
    public async Task ClearingSessionAfterCancellingNewOwnerDetachesHeldReplacedBag()
    {
        var originScenario = Open();
        var secondScenario = Open();
        var trackId = Id(1);

        originScenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        secondScenario.Database.ReturnsRow(TrackRow(trackId, "So What", AlbumId));

        using var origin = originScenario.Factory.OpenSession();
        var album = origin.Get<Album, Guid>(AlbumId)!;

        origin.Clear();
        origin.Dispose();

        await using var second = secondScenario.Factory.OpenSession();
        var track = second.Get<Track, Guid>(trackId)!;

        second.Add(album);
        album.AddTrackToTheCollectionOnly(track);

        var replaced = album.TrackList;

        album.ReplaceTracks([]);
        second.Delete(album);
        second.Clear();

        Assert.Throws<LazyInitializationException>(() => _ = replaced.Count);
    }
}
