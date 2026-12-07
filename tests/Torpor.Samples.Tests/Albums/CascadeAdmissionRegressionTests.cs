using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Albums;

public sealed class CascadeAdmissionRegressionTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletedChildRetainedInUnmodifiedCollectionIsNotResurrected(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(AlbumRow(AlbumId, "Kind"));
        scenario.Database.ReturnsRow(TrackRow(Id(1), "So What", AlbumId));
        scenario.Database.ReturnsNoRow(AlbumScenario.CreditColumns);

        await using var session = scenario.Factory.OpenSession();
        var album = session.Get<Album, Guid>(AlbumId)!;
        var track = album.Tracks.Single();

        session.Delete(track);
        await session.Flush(api);
        await session.Flush(api);

        var writes = scenario
            .Database.Commands.Select(command => command.Sql)
            .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal))
            .ToArray();

        await Assert.That(string.Join(" | ", writes)).IsEqualTo(DeleteTrack);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ChildRemovedAfterBackReferenceFailureWasNeverAdmitted(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var album = new Album(AlbumId, "Kind");
        var track = new Track(Id(1), "So What");

        album.AddTrackToTheCollectionOnly(track);
        session.Add(album);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Set both sides");
        await Assert.That(scenario.Database.Commands).IsEmpty();

        album.RemoveTrack(track);
        await session.Flush(api);

        var writes = scenario.Database.Commands.Select(command => command.Sql).ToArray();

        await Assert.That(string.Join(" | ", writes)).IsEqualTo(InsertAlbum);
    }
}
