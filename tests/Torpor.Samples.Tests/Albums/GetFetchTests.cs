using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// <c>ISession.Get</c> with a fetched collection (ADR-0017, Decision 5, Amendment 2): a hit
/// initializes the bag as <c>Initialize</c> does; a miss reads the parent and its children in one
/// call of two statements, and tracks neither unless both succeeded.
/// </summary>
public sealed class GetFetchTests
{
    private static ValueTask<Album?> Get(
        ISession session,
        SessionApi api,
        Guid id,
        Association<Album> fetch
    ) =>
        api == SessionApi.Sync
            ? ValueTask.FromResult(session.Get(id, fetch))
            : session.GetAsync(id, fetch);

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissReadsTheParentThenItsChildrenByTheRequestedId(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));

        scenario.Database.ReturnsRows(
            TrackRow(Id(1), "So What", AlbumId),
            [Values(Id(2), "Freddie", AlbumId)]
        );

        var album = await Get(session, api, AlbumId, AlbumAssociations.Tracks);
        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(2);
        await Assert.That(commands[0].Sql).IsEqualTo(SelectAlbum);
        await Assert.That(commands[0].ParameterText).IsEqualTo($"Guid:{AlbumId}");
        await Assert.That(commands[1].Sql).IsEqualTo(SelectTracksOfAlbum);
        await Assert.That(commands[1].ParameterText).IsEqualTo($"Guid:{AlbumId}");
        await Assert.That(LazyCollections.IsInitialized(album!.Tracks)).IsTrue();
        await Assert.That(album.Tracks).Count().IsEqualTo(2);
        await Assert.That(session.Get<Album, Guid>(AlbumId)).IsSameReferenceAs(album);
        await Assert.That(commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAbsentRowReturnsNullWithoutTheChildrenStatement(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "title"]);

        var album = await Get(session, api, AlbumId, AlbumAssociations.Tracks);

        await Assert.That(album).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedChildrenStatementTracksNotEvenTheParent(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));
        scenario.Database.FailsCommand(successes: 1);

        await Assert
            .That(async () => await Get(session, api, AlbumId, AlbumAssociations.Tracks))
            .Throws<InvalidOperationException>();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));

        var before = scenario.Database.Commands.Count;
        var again = session.Get<Album, Guid>(AlbumId);

        await Assert.That(again).IsNotNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(before + 1);
        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(SelectAlbum);
        await Assert.That(LazyCollections.IsInitialized(again!.Tracks)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedChildrenStatementInsideTheUsersTransactionMakesItRollbackOnly(
        SessionApi api
    )
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));
        scenario.Database.FailsCommand(successes: 1);

        await Assert
            .That(async () => await Get(session, api, AlbumId, AlbumAssociations.Tracks))
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");

        await transaction.Close(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AHitInitializesAnUninitializedBagAsInitializeDoesWithItsBatch(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));
        scenario.Database.ReturnsRow(AlbumRow(OtherAlbumId, "Sketches"));

        var first = session.Get<Album, Guid>(AlbumId)!;
        var second = session.Get<Album, Guid>(OtherAlbumId)!;

        scenario.Database.ReturnsRow(GuestRow(Id(1), "Coltrane", AlbumId));

        var album = await Get(session, api, AlbumId, AlbumAssociations.Guests);
        var commands = scenario.Database.Commands;

        await Assert.That(album).IsSameReferenceAs(first);
        await Assert.That(commands).Count().IsEqualTo(3);
        await Assert.That(commands[2].Sql).IsEqualTo(SelectGuestsOfAlbums);
        await Assert.That(LazyCollections.IsInitialized(first.Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(second.Guests)).IsTrue();

        await Get(session, api, AlbumId, AlbumAssociations.Guests);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
    }

    [Test]
    public async Task ARemovedEntityReturnsNullWithoutAnyCommand()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind of Blue"));

        var album = session.Get<Album, Guid>(AlbumId)!;

        session.Delete(album);

        var commands = scenario.Database.Commands.Count;

        await Assert.That(session.Get(AlbumId, AlbumAssociations.Reviews)).IsNull();
        await Assert.That(await session.GetAsync(AlbumId, AlbumAssociations.Reviews)).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(commands);
    }

    [Test]
    public async Task APreCancelledTokenReturnsACancelledTaskWithoutACommand()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        var task = session.GetAsync(AlbumId, AlbumAssociations.Tracks, cancelled.Token);

        await Assert.That(task.IsCanceled).IsTrue();
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullCollectionFieldNamesTheEntityAndAssociation(SessionApi api)
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Null collection"));

        var album = session.Get<Album, Guid>(AlbumId)!;

        album.ReplaceTracks(null!);

        await Assert
            .That(async () => await Get(session, api, AlbumId, AlbumAssociations.Tracks))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Album")
            .And.WithMessageContaining("Tracks")
            .And.WithMessageContaining("null");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ADescriptorOfAnotherMappingIsRejectedBeforeAnyCommand()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        var forged = OneToManyAssociation<Album, Track>.Generated(
            TrackPersistence.CriteriaShape,
            0,
            "Tracks"
        );

        await Assert.That(() => session.Get(AlbumId, forged)).Throws<ArgumentException>();

        await Assert
            .That(async () => await session.GetAsync(AlbumId, forged))
            .Throws<ArgumentException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }
}
