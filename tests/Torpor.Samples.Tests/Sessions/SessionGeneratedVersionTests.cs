using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A database-generated version (<c>xmin</c>, ADR-0016) over the fake database: the statements it
/// leaves out and returns, how the new value reaches the entity, the checked predicate, a stale
/// write, and what each failure does to the session. A board has the generated version; the order
/// of the Ordering sample is the counter that must stay as it was.
/// </summary>
public sealed class SessionGeneratedVersionTests
{
    private const uint Loaded = 4_000_000_000;

    private const string InsertBoard =
        "INSERT INTO \"boards\" (\"id\", \"title\") VALUES ($1, $2) RETURNING \"xmin\"";

    private const string UpdateBoard =
        "UPDATE \"boards\" SET \"title\" = $1 WHERE \"id\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\"";

    private const string DeleteBoard = "DELETE FROM \"boards\" WHERE \"id\" = $1 AND \"xmin\" = $2";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid ThirdId = Guid.Parse("8f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertSendsNoVersionAndTheMemberTakesTheReturnedOneAfterTheFlush(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var board = new Board(Id, "Roadmap");

        scenario.Database.ReturnsVersions(Loaded);

        await using var session = scenario.Factory.OpenSession();

        session.Add(board);
        await Assert.That(board.RowVersion).IsEqualTo(0u);

        await session.Flush(api);

        var insert = scenario.Database.Commands.Single();

        await Assert.That(insert.Sql).IsEqualTo(InsertBoard);
        await Assert.That(insert.ParameterText).IsEqualTo($"Guid:{Id} | String:Roadmap");
        await Assert.That(board.RowVersion).IsEqualTo(Loaded);
        await Assert.That(scenario.Database.WriteReaders).IsEqualTo(1);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheMemberIsNotTouchedByAFailedFlush(SessionApi api)
    {
        var scenario = Scenario();
        var board = new Board(Id, "Roadmap");

        scenario.Database.ReturnsVersions(Loaded);
        scenario.Database.FailsCommand();

        await using var session = scenario.Factory.OpenSession();

        session.Add(board);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(board.RowVersion).IsEqualTo(0u);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateBindsTheKeyThenTheVersionAsAnInt4AndTheMemberTakesTheReturnedOne(
        SessionApi api
    )
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;

        await Assert.That(board.RowVersion).IsEqualTo(Loaded);

        board.Rename("Plan");
        scenario.Database.ReturnsVersions(4_000_000_001);
        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        // 4,000,000,000 above int.MaxValue: the int4 holds its bits and PostgreSQL's xid = int4 matches.
        await Assert.That(update.Sql).IsEqualTo(UpdateBoard);

        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:Plan | Guid:{Id} | Int32:{unchecked((int)Loaded)}");

        await Assert.That(board.RowVersion).IsEqualTo(4_000_000_001u);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANextUpdateChecksTheVersionTheLastOneReturned(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(7));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;

        board.Rename("one");
        scenario.Database.ReturnsVersions(8);
        await session.Flush(api);
        board.Rename("two");
        scenario.Database.ReturnsVersions(9);
        await session.Flush(api);

        await Assert
            .That(scenario.Database.Commands[2].ParameterText)
            .IsEqualTo($"String:two | Guid:{Id} | Int32:8");

        await Assert.That(board.RowVersion).IsEqualTo(9u);
    }

    [Test]
    [Arguments(SessionApi.Sync, 0)]
    [Arguments(SessionApi.Async, 0)]
    [Arguments(SessionApi.Sync, 1)]
    [Arguments(SessionApi.Async, 1)]
    public async Task AZeroRowUpdateIsStaleInAutocommitAndInAnExplicitTransaction(
        SessionApi api,
        int transaction
    )
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;

        var open = transaction == 1 ? await session.Begin(api) : null;

        board.Rename("Plan");
        scenario.Database.AffectsRows(0);
        scenario.Database.ReturnsVersions([null]);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Board));
        await Assert.That(failure.Identifier).IsEqualTo(Id);
        await Assert.That(failure.Message).Contains(nameof(Board));
        await Assert.That(board.RowVersion).IsEqualTo(Loaded);

        if (open is not null)
        {
            await open.Rollback(api);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleUpdateInTheImplicitTransactionRollsBackTheWholeFlush(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(Loaded, Id));
        scenario.Database.ReturnsRow(BoardRow(Loaded, SecondId));

        await using var session = scenario.Factory.OpenSession();
        var first = (await session.Get<Board, Guid>(api, Id))!;
        var second = (await session.Get<Board, Guid>(api, SecondId))!;

        first.Rename("one");
        second.Rename("two");
        scenario.Database.AffectsRows(1, 0);
        scenario.Database.ReturnsVersions(11, null);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(scenario.Database.Events).Contains("rollback");
        await Assert.That(first.RowVersion).IsEqualTo(Loaded);
        await Assert.That(second.RowVersion).IsEqualTo(Loaded);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAfterAStaleFailureReturnsTheSameInstanceWithTheOldVersionAndTheWriteStaysPending(
        SessionApi api
    )
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;

        board.Rename("Plan");
        scenario.Database.AffectsRows(0);
        scenario.Database.ReturnsVersions([null]);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await session.Get<Board, Guid>(api, Id)).IsSameReferenceAs(board);
        await Assert.That(board.RowVersion).IsEqualTo(Loaded);

        scenario.Database.AffectsRows(0);
        scenario.Database.ReturnsVersions([null]);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteChecksTheVersionAndReadsNothing(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        await using var session = scenario.Factory.OpenSession();
        var board = (await session.Get<Board, Guid>(api, Id))!;

        scenario.Database.ReturnsNoRow(["id", "title", "xmin", "board_id"]);
        session.Delete(board);
        await session.Flush(api);

        var delete = scenario.Database.Commands[^1];

        await Assert.That(delete.Sql).IsEqualTo(DeleteBoard);
        await Assert
            .That(delete.ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:{unchecked((int)Loaded)}");
        await Assert.That(scenario.Database.WriteReaders).IsEqualTo(0);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchMapsEachResultSetToItsWriteAndTheCounterStillUsesAffectedRows(
        SessionApi api
    )
    {
        var scenario = Scenario(WriteBatching.Atomic);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(BoardRow(Loaded, SecondId));
        scenario.Database.ReturnsRow(BoardRow(Loaded, ThirdId));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;
        var updated = (await session.Get<Board, Guid>(api, SecondId))!;
        var deleted = (await session.Get<Board, Guid>(api, ThirdId))!;
        var inserted = new Board(Guid.NewGuid(), "New");

        order.Annotate("handle with care");
        updated.Rename("Plan");
        scenario.Database.ReturnsNoRow(["id", "title", "xmin", "board_id"]);
        session.Delete(deleted);
        session.Add(inserted);
        session.Add(new Label(Guid.NewGuid()));
        scenario.Database.ReturnsVersions(100, 200);
        await session.Flush(api);

        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(scenario.Database.WriteReaders).IsEqualTo(5);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(0);
        await Assert.That(inserted.RowVersion).IsEqualTo(100u);
        await Assert.That(updated.RowVersion).IsEqualTo(200u);
        await Assert.That(order.Version).IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertOnlyFlushGoesInOneAtomicBatchWithNoTransaction(SessionApi api)
    {
        var scenario = Scenario(WriteBatching.Atomic);
        var first = new Board(Id, "one");
        var second = new Board(SecondId, "two");

        scenario.Database.ReturnsVersions(10, 20);

        await using var session = scenario.Factory.OpenSession();

        session.Add(first);
        session.Add(second);
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(first.RowVersion).IsEqualTo(10u);
        await Assert.That(second.RowVersion).IsEqualTo(20u);
    }

    [Test]
    [Arguments(SessionApi.Sync, 0)]
    [Arguments(SessionApi.Async, 0)]
    [Arguments(SessionApi.Sync, 1)]
    [Arguments(SessionApi.Async, 1)]
    [Arguments(SessionApi.Sync, 2)]
    [Arguments(SessionApi.Async, 2)]
    public async Task AWriteThatReturnsNoVersionFailsAndDiscardsTheSessionInAutocommit(
        SessionApi api,
        int how
    )
    {
        var scenario = Scenario();
        var board = new Board(Id, "Roadmap");

        MissingVersion(scenario.Database, how);

        await using var session = scenario.Factory.OpenSession();

        session.Add(board);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert.That(board.RowVersion).IsEqualTo(0u);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAtomicBatchWhoseWriteReturnsNoVersionDiscardsTheSession(SessionApi api)
    {
        var scenario = Scenario(WriteBatching.Atomic);

        scenario.Database.ReturnsVersions(10);

        await using var session = scenario.Factory.OpenSession();

        session.Add(new Board(Id, "one"));
        session.Add(new Board(SecondId, "two"));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync, 0)]
    [Arguments(SessionApi.Async, 0)]
    [Arguments(SessionApi.Sync, 1)]
    [Arguments(SessionApi.Async, 1)]
    [Arguments(SessionApi.Sync, 2)]
    [Arguments(SessionApi.Async, 2)]
    public async Task AWriteThatReturnsNoVersionInATransactionKeepsTheSessionAndTheWritesPending(
        SessionApi api,
        int how
    )
    {
        var scenario = Scenario();
        var first = new Board(Id, "one");
        var second = new Board(SecondId, "two");

        MissingVersion(scenario.Database, how);

        await using var session = scenario.Factory.OpenSession();

        session.Add(first);
        session.Add(second);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert.That(scenario.Database.Events).Contains("rollback");
        await Assert.That(first.RowVersion).IsEqualTo(0u);

        scenario.Database.ResetReturnedVersions();
        scenario.Database.ReturnsVersions(31, 32);
        await session.Flush(api);

        await Assert.That(first.RowVersion).IsEqualTo(31u);
        await Assert.That(second.RowVersion).IsEqualTo(32u);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACounterVersionedAndAnUnversionedFlushNeverReadAReturnedVersion(
        SessionApi api
    )
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        order.Annotate("handle with care");
        session.Add(new Label(Guid.NewGuid()));
        await session.Flush(api);

        await Assert.That(scenario.Database.WriteReaders).IsEqualTo(0);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryFetchHydratesTheChildsDatabaseGeneratedVersion(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        scenario.Database.ReturnsRow([
            ("id", SecondId),
            ("title", "Card"),
            ("xmin", Loaded - 1),
            ("board_id", Id),
        ]);

        var query = session.Query<Board>().Fetch(BoardAssociations.Cards);
        var boards = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var child = boards.Single().Cards.Single();

        await Assert.That(boards.Single().RowVersion).IsEqualTo(Loaded);
        await Assert.That(child.RowVersion).IsEqualTo(Loaded - 1);
        await Assert.That(session.Get<Card, Guid>(SecondId)).IsSameReferenceAs(child);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    private static void MissingVersion(FakeDatabase database, int how)
    {
        switch (how)
        {
            case 0:
                break;

            case 1:
                database.ReturnedFieldCount = 0;
                database.ReturnsVersions(1, 2);

                break;

            default:
                database.ReturnsVersions(null, null);

                break;
        }
    }

    private static SessionScenario Scenario(WriteBatching? batching = null) =>
        new(register: Register, batching: batching);

    private static void Register(MappingCatalog catalog)
    {
        SessionScenario.RegisterOrdersAndLabels(catalog);
        catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
        catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
    }

    private static (string Name, object? Value)[] BoardRow(uint version, Guid? id = null) =>
        [("id", id ?? Id), ("title", "Roadmap"), ("xmin", version)];
}
