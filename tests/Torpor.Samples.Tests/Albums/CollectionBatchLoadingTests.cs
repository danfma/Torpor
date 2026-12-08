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
/// Batch loading of the lazy collection of an edge with <c>BatchSize(3)</c> (ADR-0017, Decision 3):
/// the guests of up to three listed albums load in one <c>fk = ANY($1)</c> statement.
/// </summary>
public sealed class CollectionBatchLoadingTests
{
    private static string Keys(params int[] numbers) =>
        "Guid[]:" + string.Join(",", numbers.Select(number => Id(number)));

    private static Guid AlbumOf(int number) => new($"a0000000-0000-0000-0000-{number:D12}");

    /// <summary>Opens a session that tracks seven albums, whose album rows were scripted.</summary>
    private static async Task<(
        SessionScenario Scenario,
        ISession Session,
        Album[] Albums
    )> OpenSeven(Album? addedFirst = null)
    {
        var scenario = Open();

        for (var number = 1; number <= 7; number++)
        {
            scenario.Database.ReturnsRow(AlbumRow(AlbumOf(number), $"Album {number}"));
        }

        var session = scenario.Factory.OpenSession();

        if (addedFirst is not null)
        {
            session.Add(addedFirst);
        }

        var albums = Enumerable
            .Range(1, 7)
            .Select(number => session.Get<Album, Guid>(AlbumOf(number))!)
            .ToArray();

        await Task.CompletedTask;

        return (scenario, session, albums);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TouchingTheFirstOwnerLoadsItAndTheNextTwoInOneArrayStatement(SessionApi api)
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;

        scenario.Database.ReturnsRows(
            GuestRow(Id(1), "Coltrane", AlbumOf(1)),
            [Values(Id(2), "Evans", AlbumOf(3))]
        );

        await session.Initialize(api, albums[0].Guests);

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(8);
        await Assert.That(commands[7].Sql).IsEqualTo(SelectGuestsOfAlbums);

        await Assert
            .That(commands[7].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(2)},{AlbumOf(3)}");

        await Assert.That(LazyCollections.IsInitialized(albums[0].Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(albums[1].Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(albums[2].Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(albums[3].Guests)).IsFalse();
        await Assert.That(albums[0].Guests.Single().Name).IsEqualTo("Coltrane");
        await Assert.That(albums[1].Guests).IsEmpty();
        await Assert.That(albums[2].Guests.Single().Name).IsEqualTo("Evans");
        await Assert.That(commands).Count().IsEqualTo(8);
    }

    [Test]
    public async Task TheNextBatchesStartWhereTheLastEndedAndALoneOwnerUsesTheScalarStatement()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();
        _ = albums[3].Guests.Count();
        _ = albums[6].Guests.Count();

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(10);
        await Assert.That(commands[7].Sql).IsEqualTo(SelectGuestsOfAlbums);
        await Assert.That(commands[8].Sql).IsEqualTo(SelectGuestsOfAlbums);

        await Assert
            .That(commands[8].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(4)},{AlbumOf(5)},{AlbumOf(6)}");

        await Assert.That(commands[9].Sql).IsEqualTo(SelectGuestsOfAlbum);
        await Assert.That(commands[9].ParameterText).IsEqualTo($"Guid:{AlbumOf(7)}");
    }

    [Test]
    public async Task TouchingALaterOwnerFirstTakesTheEarliestPendingOnes()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[4].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[7].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(5)},{AlbumOf(1)},{AlbumOf(2)}");

        await Assert.That(LazyCollections.IsInitialized(albums[0].Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(albums[1].Guests)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(albums[2].Guests)).IsFalse();
    }

    [Test]
    public async Task AnInitializedCollectionIsNotLoadedAgainByABatch()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[1].Guests.Count();
        _ = albums[0].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[7].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(2)},{AlbumOf(1)},{AlbumOf(3)}");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(8);
    }

    [Test]
    public async Task AChildTheDomainMovedToAnotherOwnerInMemoryIsStitchedByItsRowsKey()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;
        scenario.Database.ReturnsRow(GuestRow(Id(1), "Coltrane", AlbumOf(1)));
        scenario.Database.ReturnsRow(GuestRow(Id(1), "Coltrane", AlbumOf(1)));

        var guest = session.Get<Guest, Guid>(Id(1))!;

        guest.PlaceOn(albums[1]);

        scenario.Database.ReturnsRow(GuestRow(Id(1), "Coltrane", AlbumOf(1)));

        _ = albums[0].Guests.Count();

        await Assert.That(albums[0].Guests.Contains(guest)).IsTrue();
        await Assert.That(albums[1].Guests.Contains(guest)).IsFalse();
    }

    [Test]
    public async Task AFailedBatchInitializesNothingAndARetryFormsTheSameBatch()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;
        scenario.Database.FailsCommand();

        await Assert.That(() => albums[0].Guests.Count()).Throws<InvalidOperationException>();
        await Assert.That(LazyCollections.IsInitialized(albums[0].Guests)).IsFalse();
        await Assert.That(LazyCollections.IsInitialized(albums[1].Guests)).IsFalse();

        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[^1].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(2)},{AlbumOf(3)}");

        await Assert.That(LazyCollections.IsInitialized(albums[2].Guests)).IsTrue();
    }

    [Test]
    public async Task ADisposedSessionThrowsBeforeAnyStatement()
    {
        var (scenario, session, albums) = await OpenSeven();

        await session.DisposeAsync();

        await Assert.That(() => albums[0].Guests.Count()).Throws<LazyInitializationException>();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(7);
    }

    [Test]
    public async Task AnAddedOwnersCollectionIsNeverInABatch()
    {
        var added = new Album(Id(99), "Added");
        var (scenario, session, albums) = await OpenSeven(added);

        await using var open = session;

        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();

        // The added album is the first the scan meets, inside the window of the three keys.
        await Assert
            .That(scenario.Database.Commands[7].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(2)},{AlbumOf(3)}");

        await Assert.That(added.Guests).IsEmpty();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(8);
    }

    [Test]
    public async Task AnOwnerWhoseIdentifierWasAlteredInMemoryIsNotInABatch()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;

        albums[1].ChangeIdTo(Id(98));
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[7].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(3)},{AlbumOf(4)}");

        await Assert.That(LazyCollections.IsInitialized(albums[1].Guests)).IsFalse();
        await Assert.That(LazyCollections.IsInitialized(albums[3].Guests)).IsTrue();
    }

    [Test]
    public async Task AnOwnerTheSessionForgotAfterItsDeleteIsNotInABatch()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;

        scenario.Database.ReturnsNoRow(AlbumScenario.TrackColumns);
        scenario.Database.ReturnsNoRow(AlbumScenario.ReviewColumns);
        session.Delete(albums[1]);
        session.Flush();
        scenario.Database.ReturnsNoRow(AlbumScenario.GuestColumns);

        _ = albums[0].Guests.Count();

        await Assert
            .That(scenario.Database.Commands[^1].ParameterText)
            .IsEqualTo($"Guid[]:{AlbumOf(1)},{AlbumOf(3)},{AlbumOf(4)}");

        await Assert.That(LazyCollections.IsInitialized(albums[3].Guests)).IsTrue();
    }

    [Test]
    public async Task ADriverThatCannotWriteTheKeyArrayGivesAnErrorThatNamesIt()
    {
        var (scenario, session, albums) = await OpenSeven();

        await using var open = session;

        var cast = new InvalidCastException(
            "Writing values of type 'System.Guid[]' is not supported"
        );

        scenario.Database.FailsCommand(failure: cast);

        var failure = Assert.Throws<InvalidOperationException>(() => _ = albums[0].Guests.Count());

        await Assert.That(failure.Message).Contains("array parameter");
        await Assert.That(failure.InnerException).IsSameReferenceAs(cast);
        await Assert.That(LazyCollections.IsInitialized(albums[0].Guests)).IsFalse();
    }
}
