using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>ISession.Evict</c>, <c>Clear</c> and <c>Contains</c> over the fake database (ADR-0031): the
/// session forgets an entity and its pending write, never sends a statement to do so, and refuses
/// them while a flush or the dirty check walks the entries.
/// </summary>
public sealed class SessionEvictTests
{
    private const string Flushing = "is flushing";

    private const string Reading = "still executing";

    private const string DeleteOrder =
        "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"version\" = $2";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedDirtyEntityIsNotWrittenWhileAnotherOneIs(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var evicted = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var kept = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        evicted!.Annotate("never written");
        kept!.Annotate("written");
        session.Evict(evicted);
        await session.Flush(api);

        var updates = Writes(scenario, "UPDATE");

        await Assert.That(updates).Count().IsEqualTo(1);
        await Assert.That(updates[0].ParameterText).Contains(SecondId.ToString());
        await Assert.That(updates[0].ParameterText).DoesNotContain(Id.ToString());
    }

    [Test]
    public async Task EvictingTheOnlyDirtyEntityMakesTheSessionClean()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(Id))!;

        order.Annotate("changed");

        await Assert.That(session.IsDirty()).IsTrue();

        session.Evict(order);

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAnAddedEntityCancelsItsInsertAndFreesItsKey(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);
        session.Evict(order);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(session.Contains(order)).IsFalse();

        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);

        await Assert.That(Writes(scenario, "INSERT INTO \"orders\"")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingADeletedEntityCancelsItsDelete(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        session.Evict(order!);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(Statements(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAfterEvictReadsTheRowIntoANewInstance(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "read again", null));

        await using var session = scenario.Factory.OpenSession();
        var evicted = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        evicted!.Annotate("discarded");
        session.Evict(evicted);

        var read = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(read).IsNotSameReferenceAs(evicted);
        await Assert.That(read!.Notes).IsEqualTo("read again");
        await Assert.That(session.Contains(read)).IsTrue();
        await Assert.That(session.Contains(evicted)).IsFalse();
    }

    [Test]
    public async Task ContainsAnswersForThisInstanceAndNotForADeletedOne()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(Id))!;
        var added = SessionScenario.NewOrder(SecondId);

        session.Add(added);

        await Assert.That(session.Contains(order)).IsTrue();
        await Assert.That(session.Contains(added)).IsTrue();
        await Assert.That(session.Contains(SessionScenario.NewOrder(Id))).IsFalse();
        await Assert.That(session.Contains(SessionScenario.NewOrder(Guid.NewGuid()))).IsFalse();

        session.Delete(order);

        await Assert.That(session.Contains(order)).IsFalse();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AnUnmappedTypeIsRefusedAsAddRefusesIt()
    {
        var scenario = new SessionScenario();

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Contains(new Unmapped()))
            .Throws<InvalidOperationException>();
        await Assert.That(() => session.Evict(new Unmapped())).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task EvictingAnUntrackedInstanceOrTwiceDoesNothing()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(Id))!;

        session.Evict(SessionScenario.NewOrder(Id));

        await Assert.That(session.Contains(order)).IsTrue();

        session.Evict(order);
        session.Evict(order);

        await Assert.That(session.Contains(order)).IsFalse();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnEvictedInstanceDeletesItsRowByIdentifier(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade of an instance the session does not track loads the lines by key.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Evict(order!);
        session.Delete(order!);
        await session.Flush(api);

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(3);
        await Assert.That(commands[1].Sql).IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(commands[2].Sql).IsEqualTo(DeleteOrder);
        await Assert.That(commands[2].ParameterText).IsEqualTo($"Guid:{Id} | Int32:3");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingAnEvictedInstanceInsertsItAsNew(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Evict(order!);
        session.Add(order!);
        await session.Flush(api);

        await Assert.That(Writes(scenario, "INSERT INTO \"orders\"")).Count().IsEqualTo(1);
        await Assert.That(session.Contains(order!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictAfterAStaleFlushDropsTheFailedWriteAndTheSessionGoesOn(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("stale");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        session.Evict(order);

        var sent = scenario.Database.Commands.Count;

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(sent);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "current", null));

        var current = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(current).IsNotSameReferenceAs(order);
        await Assert.That(current!.Notes).IsEqualTo("current");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAnOwnerAfterAStaleFlushDropsTheOrphanItsChangeLeft(SessionApi api)
    {
        var scenario = new SessionScenario();
        var kept = Guid.NewGuid();
        var orphaned = Guid.NewGuid();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRows(
            [("id", orphaned), ("description", "first"), ("quantity", 1), ("order_id", Id)],
            [
                [kept, "second", 2, Id],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await session.Initialize(api, order!.Lines);

        var line = order.Lines.Single(candidate => candidate.Id == orphaned);

        order.RemoveLine(line);
        order.Annotate("stale");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        session.Evict(order);

        var sent = scenario.Database.Commands.Count;

        await session.Flush(api);

        await Assert.That(session.Contains(line)).IsFalse();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(sent);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANestedDirtyCheckDoesNotOpenTheFlushToEvict(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        HookedOrderPersistence.DuringCascade = () =>
        {
            HookedOrderPersistence.DuringCascade = null;
            _ = session.IsDirty();
            Refused(refusals, () => session.Evict(order!));
        };

        await session.Flush(api);

        HookedOrderPersistence.DuringCascade = null;

        await AssertRefused(refusals, 1, Flushing);
        await Assert.That(session.Contains(order!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClearDiscardsEveryPendingWrite(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "read again", null));

        await using var session = scenario.Factory.OpenSession();
        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var added = SessionScenario.NewOrder(SecondId);

        loaded!.Annotate("discarded");
        session.Add(added);
        session.Clear();

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(session.Contains(loaded)).IsFalse();
        await Assert.That(session.Contains(added)).IsFalse();

        await session.Flush(api);

        await Assert.That(Statements(scenario)).IsEmpty();

        var read = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(read).IsNotSameReferenceAs(loaded);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClearInsideATransactionKeepsItAndCommitWritesNothingCleared(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("discarded");
        session.Clear();
        await transaction.Commit(api);

        await Assert.That(Statements(scenario)).IsEmpty();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictClearAndContainsAreRefusedWhileTheFlushWrites(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        HookedOrderPersistence.DuringBindUpdate = () =>
        {
            Refused(refusals, () => session.Evict(order));
            Refused(refusals, session.Clear);
            Refused(refusals, () => session.Contains(order));
        };

        await session.Flush(api);

        HookedOrderPersistence.DuringBindUpdate = null;

        await AssertRefused(refusals, 3, Flushing);
        await Assert.That(Writes(scenario, "UPDATE")).Count().IsEqualTo(1);
        await Assert.That(session.Contains(order)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictIsRefusedDuringTheCascadePassOfAFlush(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        HookedOrderPersistence.DuringCascade = () => Refused(refusals, () => session.Evict(order!));

        await session.Flush(api);

        HookedOrderPersistence.DuringCascade = null;

        await AssertRefused(refusals, 1, Flushing);
        await Assert.That(session.Contains(order!)).IsTrue();
    }

    [Test]
    public async Task EvictIsRefusedWhileTheDirtyCheckInspectsTheCollections()
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = session.Get<Order, OrderId>(OrderId.From(Id))!;

        HookedOrderPersistence.DuringCascade = () =>
        {
            Refused(refusals, () => session.Evict(order));
            Refused(refusals, () => session.Contains(order));
        };

        var dirty = session.IsDirty();

        HookedOrderPersistence.DuringCascade = null;

        await Assert.That(dirty).IsFalse();
        await AssertRefused(refusals, 2, Flushing);
        await Assert.That(session.Contains(order)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WhileAStatementReadsEvictAndClearAreRefusedAndContainsAnswers(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();
        var answers = new List<bool>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        HookedOrderPersistence.DuringHydrate = () =>
        {
            Refused(refusals, () => session.Evict(order!));
            Refused(refusals, session.Clear);
            answers.Add(session.Contains(order!));
        };

        await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        HookedOrderPersistence.DuringHydrate = null;

        await AssertRefused(refusals, 2, Reading);
        await Assert.That(answers.SequenceEqual([true])).IsTrue();
        await Assert.That(session.Contains(order!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ContainsIsRefusedUntilAnAutomaticFlushIsCommitted(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();
        var pending = SessionScenario.NewOrder(SecondId);

        session.Add(pending);
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", null, null));

        HookedOrderPersistence.DuringHydrate = () =>
            Refused(refusals, () => session.Contains(pending));

        var orders = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .List(api);

        HookedOrderPersistence.DuringHydrate = null;

        await Assert.That(orders).Count().IsEqualTo(1);
        await AssertRefused(refusals, 1, Flushing);
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(session.Contains(pending)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFaultedSessionRefusesAllThree(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);
        var transaction = await session.Begin(api);

        session.Add(order);
        await transaction.Rollback(api);

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
        await Assert
            .That(() => session.Evict(order))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
        await Assert
            .That(session.Clear)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
        await Assert
            .That(() => session.Contains(order))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    public async Task ADisposedSessionRefusesAllThree()
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Dispose();

        await Assert.That(() => session.Evict(order)).Throws<ObjectDisposedException>();
        await Assert.That(session.Clear).Throws<ObjectDisposedException>();
        await Assert.That(() => session.Contains(order)).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task TheSessionKeepsNoReferenceToAnEvictedOrAClearedEntity()
    {
        var scenario = new SessionScenario();

        await using var session = scenario.Factory.OpenSession();

        var evicted = ReadThenLetGo(session, scenario, clear: false);
        var cleared = ReadThenLetGo(session, scenario, clear: true);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(evicted.IsAlive).IsFalse();
        await Assert.That(cleared.IsAlive).IsFalse();
    }

    /// <summary>Reads an order, changes it, and evicts it or clears the session, keeping only a weak reference.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReadThenLetGo(
        ISession session,
        SessionScenario scenario,
        bool clear
    )
    {
        var id = Guid.NewGuid();

        scenario.Database.ReturnsRow(OrderRows.Columns(id, "draft", "fragile", null));

        var order = session.Get<Order, OrderId>(OrderId.From(id))!;

        order.Annotate("changed");

        if (clear)
        {
            session.Clear();
        }
        else
        {
            session.Evict(order);
        }

        return new WeakReference(order);
    }

    private static List<ExecutedCommand> Writes(SessionScenario scenario, string statementStart) =>
        [
            .. scenario.Database.Persisted.Where(command =>
                command.Sql.StartsWith(statementStart, StringComparison.Ordinal)
            ),
        ];

    /// <summary>Every command sent that is not a query: the writes a flush sent.</summary>
    private static List<ExecutedCommand> Statements(SessionScenario scenario) =>
        [
            .. scenario.Database.Commands.Where(command =>
                !command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
            ),
        ];

    private static async Task AssertRefused(List<Exception> refusals, int count, string message)
    {
        await Assert.That(refusals).Count().IsEqualTo(count);

        foreach (var refusal in refusals)
        {
            await Assert.That(refusal).IsTypeOf<InvalidOperationException>();
            await Assert.That(refusal.Message).Contains(message);
        }
    }

    private static void Refused(List<Exception> refusals, Action call)
    {
        try
        {
            call();
        }
        catch (Exception exception)
        {
            refusals.Add(exception);
        }
    }

    private sealed class Unmapped;
}
