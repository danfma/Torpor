using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Albums;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using TUnit.Core;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Sessions;

public sealed class SessionDirtyTests
{
    [Test]
    public async Task ATrackedMemberWithAMissingBackReferenceIsDirtyAndFlushRefusesIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "Blue", OtherAlbumId));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();

        var track = session.Get<Track, Guid>(Id(1))!;

        album.AddTrackToTheCollectionOnly(track);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(3);

        await Assert
            .That(session.Flush)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not point back");
    }

    [Test]
    public async Task ARemovedMemberAfterANewMemberIsRefusedBeforeAnyAdmission()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "Blue", AlbumId));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var removed = album.Tracks.Single();
        var fresh = new Track(Id(2), "Fresh");

        session.Delete(removed);
        album.RemoveTrack(removed);
        album.AddTrack(fresh);
        album.AddTrack(removed);

        await Assert
            .That(session.Flush)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("that the session deleted");

        album.RemoveTrack(fresh);
        album.RemoveTrack(removed);

        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);
        session.Flush();

        await Assert
            .That(scenario.Database.Commands.Any(command => command.Sql == InsertTrack))
            .IsFalse();
    }

    [Test]
    public async Task ADuplicateNewMemberIsAdmittedOnlyOnce()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = new Track(Id(1), "Blue");

        album.AddTrack(track);
        album.AddTrack(track);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert
            .That(scenario.Database.Commands.Count(command => command.Sql == InsertTrack))
            .IsEqualTo(1);

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task AnInitializedCollectionAdditionIsDirtyAndFlushAcceptsIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        _ = album.Tracks.Count();
        album.AddTrack(new Track(Id(1), "So What"));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(2);

        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(InsertTrack);
    }

    [Test]
    public async Task InspectingAReplacementCollectionDoesNotAdoptOrTrackIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var child = new Review(Id(1), "Five stars");
        var replacement = new List<Review> { child };

        child.PlaceOn(album);
        album.ReplaceReviews(replacement);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(album.Reviews).IsSameReferenceAs(replacement);

        replacement.Clear();

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);
    }

    [Test]
    public async Task FreshAndAddedSessionsAreInspectedWithoutOpeningAConnection()
    {
        var scenario = Open();
        using var session = scenario.Factory.OpenSession();
        var connections = scenario.Database.ConnectionsCreated;

        await Assert.That(session.IsDirty()).IsFalse();

        session.Add(new Album(AlbumId, "Kind"));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.Events).IsEmpty();
        await Assert.That(scenario.Database.ConnectionsCreated).IsEqualTo(connections);

        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task LoadedChangesCanBeRevertedAndFlushAcceptsTheNewSnapshot()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        await Assert.That(session.IsDirty()).IsFalse();

        album.Retitle("Blue");

        await Assert.That(session.IsDirty()).IsTrue();

        album.Retitle("Kind");

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);

        album.Retitle("Blue");
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task ARemovedEntityIsDirtyWithoutLoadingItsCollections()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Delete(album);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AQueuedCascadeChildIsDirtyWithoutLoadingOrAdmittingIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var child = new Track(Id(1), "So What");

        album.AddTrack(child);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);

        // A real cascade would admit child, so adding a different instance with its key would fail.
        var replacement = new Track(Id(1), "Replacement");

        replacement.PlaceOn(album);
        await Assert.That(() => session.Add(replacement)).ThrowsNothing();
        await Assert.That(session.Get<Track, Guid>(replacement.Id)).IsSameReferenceAs(replacement);
    }

    [Test]
    public async Task InspectingThenRemovingACascadeOnlyChildLeavesNoInsertPending()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var child = new Track(Id(1), "So What");

        album.AddTrack(child);

        await Assert.That(session.IsDirty()).IsTrue();

        album.RemoveTrack(child);

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert
            .That(
                scenario.Database.Commands.Where(command =>
                    !command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
                )
            )
            .IsEmpty();
    }

    [Test]
    public async Task RemovingALoadedOrphanIsDirtyAndInspectionDoesNotMarkItDeleted()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var child = album.Tracks.Single();

        album.RemoveTrack(child);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(2);

        album.AddTrack(child);

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(2);
    }

    [Test]
    public async Task InspectionDoesNotChangeTheStatementsOfTheFollowingFlush()
    {
        var direct = CollectionOnlyChange();
        var inspected = CollectionOnlyChange();

        using var directSession = direct.Session;
        using var inspectedSession = inspected.Session;

        await Assert.That(inspectedSession.IsDirty()).IsTrue();
        await Assert.That(inspectedSession.IsDirty()).IsTrue();

        directSession.Flush();
        inspectedSession.Flush();

        await Assert.That(inspectedSession.IsDirty()).IsFalse();
        await Assert.That(directSession.IsDirty()).IsFalse();

        await Assert.That(Statements(inspected.Scenario)).IsEqualTo(Statements(direct.Scenario));

        // Also cancel the added child after inspection, before flushing. Admission would leave
        // an INSERT behind even though the collection no longer contains that child.
        var cancelledDirect = CollectionOnlyChange();
        var cancelledInspected = CollectionOnlyChange();

        using var cancelledDirectSession = cancelledDirect.Session;
        using var cancelledInspectedSession = cancelledInspected.Session;

        await Assert.That(cancelledInspectedSession.IsDirty()).IsTrue();

        var directAlbum = cancelledDirectSession.Get<Album, Guid>(AlbumId)!;
        var inspectedAlbum = cancelledInspectedSession.Get<Album, Guid>(AlbumId)!;

        directAlbum.RemoveTrack(directAlbum.Tracks.Single());
        inspectedAlbum.RemoveTrack(inspectedAlbum.Tracks.Single());
        cancelledDirectSession.Flush();
        cancelledInspectedSession.Flush();

        await Assert
            .That(Statements(cancelledInspected.Scenario))
            .IsEqualTo(Statements(cancelledDirect.Scenario));
    }

    [Test]
    public async Task AReplacedOrphanDeletingCollectionIsDirtyWithoutBeingAdopted()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var replacement = new List<Track>();

        album.ReplaceTracks(replacement);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(album.TrackList).IsSameReferenceAs(replacement);
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);

        await Assert
            .That(session.Flush)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was replaced");
    }

    [Test]
    public async Task AnUnmodifiedSharedBagIsDirtyBecauseTheFlushWouldRefuseIt()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(AlbumRow(OtherAlbumId, "Blue"));

        using var session = scenario.Factory.OpenSession();
        var first = session.Get<Album, Guid>(AlbumId)!;
        var second = session.Get<Album, Guid>(OtherAlbumId)!;

        first.ShareTracksWith(second);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(second.Tracks)).IsFalse();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(2);
        await Assert.That(session.Flush).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AnUntrackedMemberWithoutPersistCascadeIsCleanAndNeverAdmitted()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;

        album.AddGuest(new Guest(Id(1), "Miles"));

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(1);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    private static (SessionScenario Scenario, ISession Session) CollectionOnlyChange()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var orphan = album.Tracks.Single();

        album.RemoveTrack(orphan);
        album.AddTrack(new Track(Id(2), "Freddie"));
        return (scenario, session);
    }

    private static string Statements(SessionScenario scenario) =>
        string.Join(
            "\n",
            scenario.Database.Commands.Select(command => $"{command.Sql}: {command.ParameterText}")
        );
}
