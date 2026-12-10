using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Binders.BinderScenario;

namespace Torpor.Samples.Tests.Binders;

/// <summary>
/// A membership change of a loaded owner versioned by <c>xmin</c> writes its key to itself in a guard
/// that returns the new version (ADR-0024, Decision 2), over the fake database.
/// </summary>
public sealed class GeneratedOwnerGuardTests
{
    private const uint Loaded = 4_000_000_000;
    private const uint Guarded = 4_000_000_001;
    private const uint Inserted = 4_000_000_002;

    private const string GuardBoard =
        "UPDATE \"boards\" SET \"id\" = \"id\" WHERE \"id\" = $1 AND \"xmin\" = $2 RETURNING \"xmin\"";

    private const string UpdateBoardAfterGuard =
        "UPDATE \"boards\" SET \"title\" = $1 WHERE \"id\" = $2 RETURNING \"xmin\"";

    private const string GuardArchive =
        "UPDATE \"vault\".\"archives\" SET \"id\" = \"id\" WHERE \"id\" = $1 AND \"xmin\" = $2 RETURNING \"xmin\"";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingACardToABoardGuardsItWithAnXminWriteThenInsertsAndAdoptsTheGuardsVersion(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;
        var card = new Card(Guid.NewGuid(), "Plan");

        card.PlaceOn(board);
        board.Add(card);
        scenario.Database.ReturnsVersions(Guarded, Inserted);
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert.That(writes.Count).IsEqualTo(2);
        await Assert.That(writes[0].Sql).IsEqualTo(GuardBoard);
        await Assert.That(writes[1].Sql).StartsWith("INSERT INTO \"cards\"");

        await Assert
            .That(writes[0].ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:{unchecked((int)Loaded)}");

        await Assert.That(board.RowVersion).IsEqualTo(Guarded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARenamedBoardWithANewCardSendsTheGuardTheInsertThenTheColumnUpdateWithNoVersionPredicate(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;
        var card = new Card(Guid.NewGuid(), "Plan");

        card.PlaceOn(board);
        board.Add(card);
        board.Rename("Renamed");
        scenario.Database.ReturnsVersions(Guarded, Inserted, Guarded);
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert.That(writes.Count).IsEqualTo(3);
        await Assert.That(writes[0].Sql).IsEqualTo(GuardBoard);
        await Assert.That(writes[2].Sql).IsEqualTo(UpdateBoardAfterGuard);
        await Assert.That(writes[2].ParameterText).IsEqualTo($"String:Renamed | Guid:{Id}");
        await Assert.That(board.RowVersion).IsEqualTo(Guarded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleXminGuardFailsBeforeTheInsertIsSent(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;
        var card = new Card(Guid.NewGuid(), "Plan");

        card.PlaceOn(board);
        board.Add(card);
        scenario.Database.AffectsRows(0);
        scenario.Database.ReturnsVersions([null]);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Board));
        await Assert
            .That(Writes(scenario).Select(command => command.Sql).SequenceEqual([GuardBoard]))
            .IsTrue();
        await Assert.That(board.RowVersion).IsEqualTo(Loaded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningCollectionOfAnXminOwnerGuardsItWithItsSchemaQualifiedTable(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow([("id", Id), ("xmin", Loaded)]);

        await using var session = scenario.Factory.OpenSession();
        var archive = (await session.Get<Archive, Guid>(api, Id))!;

        archive.Folios.Add(new Folio(Guid.NewGuid(), "Folio"));
        scenario.Database.ReturnsVersions(Guarded, Inserted);
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert.That(writes[0].Sql).IsEqualTo(GuardArchive);
        await Assert.That(writes[1].Sql).StartsWith("INSERT INTO \"vault\".\"folios\"");
        await Assert.That(archive.RowVersion).IsEqualTo(Guarded);
    }

    private static SessionScenario Open() => new(register: Register);

    private static void Register(MappingCatalog catalog)
    {
        SessionScenario.RegisterOrdersAndLabels(catalog);
        catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
        catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        catalog.Add<ArchivePersistence, Archive, Guid, ArchiveSnapshot>();
        catalog.Add<FolioPersistence, Folio, Guid, FolioSnapshot>();
    }

    private static (string Name, object? Value)[] BoardRow(uint version) =>
        [("id", Id), ("title", "Roadmap"), ("xmin", version)];
}
