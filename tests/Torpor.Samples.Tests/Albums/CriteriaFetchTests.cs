using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// <c>ICriteria.Fetch</c> of a collection (ADR-0017, Decision 5): the parents' statement unchanged,
/// then one <c>fk = ANY($1)</c> statement for the collections of every returned parent, filled
/// before <c>List</c> returns.
/// </summary>
public sealed class CriteriaFetchTests
{
    private const string SelectAlbums = "SELECT \"id\", \"title\" FROM \"albums\"";

    private const string SelectTracksOfAlbums =
        "SELECT \"id\", \"title\", \"album_id\" FROM \"tracks\" WHERE \"album_id\" = ANY($1)";

    private static Guid AlbumOf(int number) => new($"a0000000-0000-0000-0000-{number:D12}");

    private static void ReturnsAlbums(SessionScenario scenario, params int[] numbers) =>
        scenario.Database.ReturnsRows(
            AlbumRow(AlbumOf(numbers[0]), $"Album {numbers[0]}"),
            [.. numbers.Skip(1).Select(number => Values(AlbumOf(number), $"Album {number}"))]
        );

    private static ValueTask<IList<Album>> List(ICriteria<Album> criteria, SessionApi api) =>
        api == SessionApi.Sync ? ValueTask.FromResult(criteria.List()) : criteria.ListAsync();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ThreeParentsLoadTheirTracksInASecondArrayStatementInResultOrder(
        SessionApi api
    )
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        ReturnsAlbums(scenario, 3, 1, 2);

        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "So What", AlbumOf(1)),
            [Values(Id(2), "Blue in Green", AlbumOf(3)), Values(Id(3), "Freddie", AlbumOf(1))]
        );

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(2);
        await Assert.That(commands[0].Sql).IsEqualTo(SelectAlbums);
        await Assert.That(commands[1].Sql).IsEqualTo(SelectTracksOfAlbums);

        await Assert
            .That(commands[1].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(3)},{AlbumOf(1)},{AlbumOf(2)}");

        await Assert
            .That(albums.All(album => LazyCollections.IsInitialized(album.Tracks)))
            .IsTrue();

        await Assert.That(albums[0].Tracks.Single().Title).IsEqualTo("Blue in Green");

        await Assert
            .That(string.Join(",", albums[1].Tracks.Select(track => track.Title)))
            .IsEqualTo("So What,Freddie");

        await Assert.That(albums[2].Tracks).IsEmpty();
        await Assert.That(albums[1].Tracks.First().AlbumId).IsEqualTo(AlbumOf(1));
        await Assert.That(commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OneParentUsesTheScalarStatement(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        ReturnsAlbums(scenario, 1);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumOf(1)));

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectTracksOfAlbum);

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{AlbumOf(1)}");

        await Assert.That(LazyCollections.IsInitialized(albums[0].Tracks)).IsTrue();
        await Assert.That(albums[0].Tracks).Count().IsEqualTo(1);
    }

    [Test]
    public async Task NoParentOrTakeZeroSendsOnlyTheParentsStatement()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "title"]);
        scenario.Database.ReturnsNoRow(["id", "title"]);

        var none = session.Query<Album>().Fetch(AlbumAssociations.Tracks).List();
        var zero = await session.Query<Album>().Take(0).Fetch(AlbumAssociations.Tracks).ListAsync();

        await Assert.That(none).IsEmpty();
        await Assert.That(zero).IsEmpty();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task TwoAssociationsRunInCallOrderAndTheSameOneTwiceRunsOnce()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        ReturnsAlbums(scenario, 1, 2);
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        var albums = session
            .Query<Album>()
            .Fetch(AlbumAssociations.Guests)
            .Fetch(AlbumAssociations.Tracks)
            .Fetch(AlbumAssociations.Guests)
            .List();

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(3);
        await Assert.That(commands[1].Sql).IsEqualTo(SelectGuestsOfAlbums);
        await Assert.That(commands[2].Sql).IsEqualTo(SelectTracksOfAlbums);

        await Assert
            .That(albums.All(album => LazyCollections.IsInitialized(album.Guests)))
            .IsTrue();

        await Assert
            .That(albums.All(album => LazyCollections.IsInitialized(album.Tracks)))
            .IsTrue();

        await Assert.That(LazyCollections.IsInitialized(albums[0].Reviews)).IsFalse();
    }

    [Test]
    public async Task CountIgnoresTheFetch()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("count", 4L)]);

        var count = session.Query<Album>().Fetch(AlbumAssociations.Tracks).Count();

        await Assert.That(count).IsEqualTo(4L);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task SeparateDescriptorsOfTheSameEdgeFetchOnce()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        var sameEdge = OneToManyAssociation<Album, Track>.Generated(
            AlbumPersistence.CriteriaShape,
            0,
            "Tracks"
        );

        ReturnsAlbums(scenario, 1);
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        var albums = session.Query<Album>().Fetch(AlbumAssociations.Tracks).Fetch(sameEdge).List();

        await Assert.That(albums).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ATrackedParentWithAnInitializedCollectionIsNotFetchedAgain()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumOf(1), "Album 1"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumOf(1)));

        var tracked = session.Get<Album, Guid>(AlbumOf(1))!;

        _ = tracked.Tracks.Count();

        ReturnsAlbums(scenario, 1, 2);
        scenario.Database.ReturnsRow(TrackRow(Id(2), "Freddie", AlbumOf(2)));

        var albums = session.Query<Album>().Fetch(AlbumAssociations.Tracks).List();
        var commands = scenario.Database.Commands;

        await Assert.That(albums[0]).IsSameReferenceAs(tracked);
        await Assert.That(commands).Count().IsEqualTo(4);
        await Assert.That(commands[3].Sql).IsEqualTo(SelectTracksOfAlbum);
        await Assert.That(commands[3].ParameterText).IsEqualTo($"Guid:{AlbumOf(2)}");
        await Assert.That(tracked.Tracks.Single().Title).IsEqualTo("So What");
        await Assert.That(albums[1].Tracks.Single().Title).IsEqualTo("Freddie");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheSameParentTwiceHasOneFetchEntryAndItsBagIsFilledOnce(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        ReturnsAlbums(scenario, 1, 1);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "One", AlbumOf(1)));

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        await Assert.That(albums).Count().IsEqualTo(2);
        await Assert.That(albums[0]).IsSameReferenceAs(albums[1]);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{AlbumOf(1)}");

        await Assert.That(albums[0].Tracks).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AForeignBagIsSkippedWithoutInitializingItsRealOwner(
        SessionApi api,
        bool anotherSession
    )
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        await using var otherSession = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumOf(1), "Fetched parent"));
        scenario.Database.ReturnsRow(AlbumRow(AlbumOf(2), "Real owner"));

        var parent = session.Get<Album, Guid>(AlbumOf(1))!;
        var realOwner = (anotherSession ? otherSession : session).Get<Album, Guid>(AlbumOf(2))!;

        realOwner.ShareTracksWith(parent);
        session.FlushMode = FlushMode.Manual;
        ReturnsAlbums(scenario, 1);

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        await Assert.That(albums[0]).IsSameReferenceAs(parent);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(LazyCollections.IsInitialized(realOwner.Tracks)).IsFalse();
        await Assert.That(parent.TrackList).IsSameReferenceAs(realOwner.TrackList);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAddedParentsWrappedBagIsNotFetchedAndKeepsItsMembers(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        var parent = new Album(AlbumOf(1), "Added");
        var track = new Track(Id(1), "Pending member");

        parent.AddTrack(track);
        session.Add(parent);
        session.FlushMode = FlushMode.Manual;
        ReturnsAlbums(scenario, 1);

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        await Assert.That(albums[0]).IsSameReferenceAs(parent);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(LazyCollections.IsInitialized(parent.Tracks)).IsTrue();
        await Assert.That(parent.Tracks.Single()).IsSameReferenceAs(track);
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AFetchedBagOmitsAChildDeletedInThisSession(SessionApi api, bool severalOwners)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(GuestRow(Id(1), "Deleted", AlbumOf(1)));

        var removed = session.Get<Guest, Guid>(Id(1))!;

        session.Delete(removed);
        session.FlushMode = FlushMode.Manual;
        ReturnsAlbums(scenario, severalOwners ? [1, 2] : [1]);
        scenario.Database.ReturnsRow(GuestRow(Id(1), "Deleted", AlbumOf(1)));

        var albums = await List(session.Query<Album>().Fetch(AlbumAssociations.Guests), api);

        await Assert.That(albums[0].Guests).IsEmpty();
        await Assert.That(LazyCollections.IsInitialized(albums[0].Guests)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
    }

    [Test]
    public async Task PagingAppliesToTheParentsOnly()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        ReturnsAlbums(scenario, 1, 2);

        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "One", AlbumOf(1)),
            [
                Values(Id(2), "Two", AlbumOf(1)),
                Values(Id(3), "Three", AlbumOf(1)),
                Values(Id(4), "Four", AlbumOf(2)),
                Values(Id(5), "Five", AlbumOf(2)),
                Values(Id(6), "Six", AlbumOf(2)),
            ]
        );

        var albums = session
            .Query<Album>()
            .OrderBy(AlbumColumns.Title)
            .Skip(1)
            .Take(2)
            .Fetch(AlbumAssociations.Tracks)
            .List();

        var commands = scenario.Database.Commands;

        await Assert.That(commands[0].Sql).Contains("ORDER BY \"title\"");
        await Assert.That(commands[0].Sql).Contains("LIMIT");
        await Assert.That(commands[1].Sql).IsEqualTo(SelectTracksOfAlbums);
        await Assert.That(albums[0].Tracks).Count().IsEqualTo(3);
        await Assert.That(albums[1].Tracks).Count().IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AutoFlushRunsOnceBeforeTheParentsAndTheFetchRunsInTheSameImplicitTransaction(
        SessionApi api
    )
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        session.Add(new Album(AlbumOf(9), "Pending"));
        ReturnsAlbums(scenario, 1, 2);
        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);

        await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api);

        var commands = scenario.Database.Commands;

        await Assert
            .That(string.Join("|", commands.Select(command => command.Sql)))
            .IsEqualTo(string.Join("|", InsertAlbum, SelectAlbums, SelectTracksOfAlbums));

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFetchStatementTracksNothingAndRestoresTheFlushedWrite(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        var pending = new Album(AlbumOf(9), "Pending");

        session.Add(pending);
        ReturnsAlbums(scenario, 1, 2);
        scenario.Database.FailsCommand(successes: 2);

        await Assert
            .That(async () =>
                await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api)
            )
            .Throws<InvalidOperationException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        session.Flush();

        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(InsertAlbum);

        scenario.Database.ReturnsRow(AlbumRow(AlbumOf(1), "Album 1"));

        var before = scenario.Database.Commands.Count;
        var reloaded = session.Get<Album, Guid>(AlbumOf(1));

        await Assert.That(reloaded).IsNotNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(before + 1);
        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(SelectAlbum);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFetchStatementInsideTheUsersTransactionKeepsTheParentsAndInitializesNoBag(
        SessionApi api
    )
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        ReturnsAlbums(scenario, 1, 2);
        scenario.Database.FailsCommand(successes: 1);

        await Assert
            .That(async () =>
                await List(session.Query<Album>().Fetch(AlbumAssociations.Tracks), api)
            )
            .Throws<InvalidOperationException>();

        var commandsBefore = scenario.Database.Commands.Count;
        var album = session.Get<Album, Guid>(AlbumOf(1))!;

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(commandsBefore);
        await Assert.That(LazyCollections.IsInitialized(album.Tracks)).IsFalse();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");

        await transaction.Close(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultFetchesForItsOneResultAndTheBagStaysReadableAfterDispose(
        SessionApi api
    )
    {
        var scenario = Open();
        var session = scenario.Factory.OpenSession();
        var criteria = session.Query<Album>().Fetch(AlbumAssociations.Tracks);

        ReturnsAlbums(scenario, 1);
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumOf(1)));

        var album =
            api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

        await session.DisposeAsync();

        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectTracksOfAlbum);
        await Assert.That(album!.Tracks.Single().Title).IsEqualTo("So What");
    }

    [Test]
    public async Task ADescriptorOfAnotherMappingIsRejectedAtComposition()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        var forged = OneToManyAssociation<Album, Track>.Generated(
            TrackPersistence.CriteriaShape,
            0,
            "Tracks"
        );

        var outOfRange = OneToManyAssociation<Album, Track>.Generated(
            AlbumPersistence.CriteriaShape,
            9,
            "Tracks"
        );

        var otherChild = OneToManyAssociation<Album, Review>.Generated(
            AlbumPersistence.CriteriaShape,
            0,
            "Tracks"
        );

        await Assert.That(() => session.Query<Album>().Fetch(forged)).Throws<ArgumentException>();

        await Assert
            .That(() => session.Query<Album>().Fetch(outOfRange))
            .Throws<ArgumentException>();

        await Assert
            .That(() => session.Query<Album>().Fetch(otherChild))
            .Throws<ArgumentException>();

        await Assert
            .That(() => session.Query<Album>().Fetch(null!))
            .Throws<ArgumentNullException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }
}
