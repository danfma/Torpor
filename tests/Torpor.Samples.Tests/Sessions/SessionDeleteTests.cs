using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>ISession.Delete</c> over the fake database (ADR-0007): it marks the entity and sends nothing
/// until the flush, which writes inserts, then updates, then deletes.
/// </summary>
public sealed class SessionDeleteTests
{
    private const string DeleteOrder =
        "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"version\" = $2";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingALoadedEntitySendsNothingUntilTheFlush(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        await session.Flush(api);

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(3);
        await Assert.That(commands[1].Sql).IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(commands[2].Sql).IsEqualTo(DeleteOrder);
        await Assert.That(commands[2].ParameterText).IsEqualTo($"Guid:{Id} | Int32:3");
        await Assert.That(commands[2].InTransaction).IsFalse();
        await Assert.That(scenario.Database.Events).IsEqualTo("open");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingANewUnflushedEntityCancelsItsInsert(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);
        session.Delete(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.Events).IsEqualTo("");

        // The key is free again: a new instance can be added and inserted.
        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).StartsWith("INSERT INTO \"orders\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingTwiceSendsOneDelete(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        session.Delete(order!);
        await session.Flush(api);
        await session.Flush(api);

        var deletes = scenario.Database.Commands.Where(command => command.Sql == DeleteOrder);

        await Assert.That(deletes).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetOfARemovedEntityReturnsNullWithoutAQuery(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        var removed = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(removed).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAfterTheDeleteFlushedAsksTheDatabaseAgain(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();
        scenario.Database.ReturnsNoRow();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        await session.Flush(api);

        var gone = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(gone).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(4);
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[3].Sql).StartsWith("SELECT");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddOfTheRemovedInstanceCancelsTheDelete(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        session.Add(order!);
        await session.Flush(api);

        var again = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(ReferenceEquals(again, order)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARemovedEntityIsNotUpdatedAndAReAddedOneKeepsItsChanges(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        session.Delete(order);
        session.Add(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(
                "UPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ChangesToARemovedEntityAreNotWritten(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        session.Delete(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(DeleteOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnUntrackedInstanceDeletesItByIdentifier(SessionApi api)
    {
        var scenario = new SessionScenario();

        // The instance's lines are not trusted to be the database's: the cascade loads them.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();

        session.Delete(SessionScenario.NewOrder(Id));
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(DeleteOrder);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:0");
    }

    [Test]
    public async Task DeletingAnotherInstanceOfATrackedIdentifierThrows()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(() => session.Delete(SessionScenario.NewOrder(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");
    }

    [Test]
    public async Task AddingAnotherInstanceOfAnIdentifierMarkedForDeletionThrowsWithItsOwnMessage()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var loaded = session.Get<Order, OrderId>(OrderId.From(Id));

        session.Delete(loaded!);

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is marked for deletion")
            .And.HasMessageContaining("flush before adding another instance")
            .And.HasMessageContaining(Id.ToString());

        // An instance the session never saw is marked for deletion too.
        session.Delete(SessionScenario.NewOrder(SecondId));

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(SecondId)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is marked for deletion");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryUnderManualFlushGivesBackTheSameInstanceOfAMarkedRow(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        session.FlushMode = FlushMode.Manual;

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        var found = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .List(api);

        await Assert.That(found).Count().IsEqualTo(1);
        await Assert.That(ReferenceEquals(found[0], order)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryUnderAutoFlushSendsThePendingDeleteBeforeTheSelect(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();
        scenario.Database.ReturnsNoRow([
            .. OrderRows.Columns(Id, "draft", "fragile", null).Select(column => column.Name),
        ]);

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        var found = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .List(api);

        await Assert.That(found).IsEmpty();

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(4);
        await Assert.That(commands[1].Sql).IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(commands[2].Sql).IsEqualTo(DeleteOrder);
        await Assert.That(commands[3].Sql).IsEqualTo("SELECT * FROM orders");
    }

    [Test]
    public async Task DeletingNullThrows()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert.That(() => session.Delete<Order>(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task DeletingAnUnmappedEntityThrows()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Delete(new UnmappedThing()))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task DeletingOnADisposedSessionThrows()
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();

        await session.DisposeAsync();

        await Assert
            .That(() => session.Delete(SessionScenario.NewOrder(Id)))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteInAnExplicitTransactionIsSentByTheFlushInsideIt(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        await transaction.Commit(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(DeleteOrder);
        await Assert.That(scenario.Database.Commands[2].InTransaction).IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushWritesInsertsThenUpdatesThenDeletesAcrossTypes(SessionApi api)
    {
        var scenario = new SessionScenario();
        var secondOrder = Guid.Parse("8f9619ff-8b86-d011-b42d-00c04fc964ff");

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var updated = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var deleted = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        // Written in the opposite order of the flush's: delete, update, then two inserts of two
        // types; the order's type ranks above the label's, so the label is inserted first.
        session.Delete(deleted!);
        updated!.Annotate("changed");
        session.Add(new Label(Guid.NewGuid()));
        session.Add(SessionScenario.NewOrder(secondOrder));
        await session.Flush(api);

        var sql = scenario.Database.Commands.Skip(2).Select(command => command.Sql).ToArray();

        await Assert.That(sql).Count().IsEqualTo(5);
        // The deleted order's lines load with the other tracked order's (BatchSize(25), ADR-0016).
        await Assert.That(sql[0]).IsEqualTo(SessionScenario.SelectOrderLinesOfOrders);
        await Assert.That(sql[1]).StartsWith("INSERT INTO \"labels\"");
        await Assert.That(sql[2]).StartsWith("INSERT INTO \"orders\"");
        await Assert.That(sql[3]).StartsWith("UPDATE \"orders\"");
        await Assert.That(sql[4]).IsEqualTo(DeleteOrder);
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchWithAVersionedUpdateAndDeleteHoldsThemInOrderInTheImplicitTransaction(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var updated = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var deleted = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        session.Delete(deleted!);
        updated!.Annotate("changed");
        session.Add(new Label(Guid.NewGuid()));
        await session.Flush(api);

        var writes = scenario.Database.Commands.Skip(3).ToArray();

        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(writes).Count().IsEqualTo(3);
        await Assert
            .That(writes.All(command => command is { InBatch: true, InTransaction: true }))
            .IsTrue();
        await Assert.That(writes[0].Sql).StartsWith("INSERT INTO \"labels\"");
        await Assert.That(writes[1].Sql).StartsWith("UPDATE \"orders\"");
        await Assert.That(writes[2].Sql).IsEqualTo(DeleteOrder);
        // The orders are versioned, so the batch goes through the implicit transaction (ADR-0010).
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedDeleteStaysPendingAndTheRetrySendsIt(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        scenario.Database.FailsCommand(failure: new FakeDbException("deadlock", "40P01"));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("deadlock");

        // Still removed, not loaded again.
        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(Id))).IsNull();

        await session.Flush(api);

        await Assert
            .That(scenario.Database.Persisted.Count(command => command.Sql == DeleteOrder))
            .IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailureInTheImplicitTransactionRollsBackAndKeepsTheDeleteAndTheInsertPending(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        session.Add(new Label(Guid.NewGuid()));

        // The insert succeeds, the delete after it fails.
        scenario.Database.FailsCommand(
            successes: 1,
            failure: new FakeDbException("deadlock", "40P01")
        );

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("deadlock");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(PersistedWrites(scenario)).IsEmpty();

        await session.Flush(api);

        var persisted = PersistedWrites(scenario);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,begin,commit");
        await Assert.That(persisted).Count().IsEqualTo(2);
        await Assert.That(persisted[0]).StartsWith("INSERT INTO \"labels\"");
        await Assert.That(persisted[1]).IsEqualTo(DeleteOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushInsideAnExplicitTransactionKeepsTheDeletePendingAndMakesItRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        scenario.Database.FailsCommand(failure: new FakeDbException("deadlock", "40P01"));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("deadlock");

        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(Id))).IsNull();
        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetNeverReturnsARemovedEntityWhoseRowIsFoundUnderAnotherKey(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        session.FlushMode = FlushMode.Manual;

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);

        // The database matches the requested key to the row of the removed entity, as a
        // case-insensitive collation matches "ABC" to "abc".
        var found = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        await Assert.That(found).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteOfAnEntityWhoseIdentifierWasAlteredThrowsAndSendsNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE, once the identifier is restored.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        AlterId(order!, SecondId);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("identifier of an instance of")
            .And.HasMessageContaining("was altered from")
            .And.HasMessageContaining(Id.ToString())
            .And.HasMessageContaining(SecondId.ToString());

        // Only the get of the order: the cascade did not read the lines of the altered identifier.
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        // The delete stays pending: with the identifier restored, the next flush loads the lines
        // of the order and sends the DELETE.
        AlterId(order!, Id);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(DeleteOrder);
        await Assert
            .That(scenario.Database.Commands[2].ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:3");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateOfAnEntityWhoseIdentifierWasAlteredThrowsAndSendsNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        AlterId(order, SecondId);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was altered from");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        AlterId(order, Id);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("UPDATE \"orders\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAlteredIdentifierOfAnUnchangedEntityIsNotChecked(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        AlterId(order!, SecondId);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddOfADeletedInstanceTheSessionNeverSawInsertsIt(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Delete(order);
        session.Add(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).StartsWith("INSERT INTO \"orders\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteOfAnEntityWhoseIdentifierWasAlteredThrowsAndNoRowIsDeleted(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        AlterId(order!, SecondId);

        await Assert
            .That(() => session.Delete(order!))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was altered from")
            .And.HasMessageContaining(Id.ToString())
            .And.HasMessageContaining(SecondId.ToString());

        // Nothing was marked: the flush sends no DELETE, neither of the old row nor of the new key.
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteAddDeleteOfAnInstanceTheSessionNeverSawStillDeletesItsRow(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        // The second delete returns the instance to the never-seen delete, whose cascade loads the
        // lines its row may have before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Delete(order);
        session.Add(order);
        session.Delete(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(DeleteOrder);
    }

    private static void AlterId(Order order, Guid id) =>
        typeof(Order)
            .GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(order, OrderId.From(id));

    /// <summary>The SQL of the writes that survived, leaving out the selects that loaded entities.</summary>
    private static string[] PersistedWrites(SessionScenario scenario) =>
        [
            .. scenario
                .Database.Persisted.Select(command => command.Sql)
                .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal)),
        ];

    private sealed class UnmappedThing;
}
