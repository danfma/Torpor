using System;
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
        var replacement = new System.Collections.Generic.List<Review> { child };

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
        session.Add(replacement);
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
        await Assert.That(Statements(inspect: true)).IsEqualTo(Statements(inspect: false));
    }

    private static string Statements(bool inspect)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var orphan = album.Tracks.Single();

        album.RemoveTrack(orphan);
        album.AddTrack(new Track(Id(2), "Freddie"));
        album.Retitle("Blue");

        if (inspect)
        {
            if (!session.IsDirty() || !session.IsDirty())
            {
                throw new InvalidOperationException(
                    "The insert, update and orphan delete must be dirty."
                );
            }
        }

        session.Flush();

        return string.Join(
            "\n",
            scenario.Database.Commands.Select(command => $"{command.Sql}: {command.ParameterText}")
        );
    }
}
