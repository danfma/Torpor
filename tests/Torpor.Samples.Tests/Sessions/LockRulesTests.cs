using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// The rules every locking call of the session follows before it sends anything (ADR-0020,
/// Decisions 1, 2 and 7): the mode is validated first, <see cref="LockMode.None"/> is today's call,
/// a lock needs a transaction, and the usual refusals of a session apply.
/// </summary>
public sealed class LockRulesTests
{
    private const LockMode Undefined = (LockMode)4;

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task ALockedGetWithoutATransactionIsRefusedBeforeAnyStatement(
        SessionApi api,
        LockMode lockMode
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id), lockMode))
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    /// <summary>The check precedes the identity-map lookup: an entity that would need no statement is refused too.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetOfANewEntityWithoutATransactionIsRefusedToo(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockWithoutATransactionIsRefusedBeforeTheEntityIsLookedUp(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var added = SessionScenario.NewOrder(Id);

        session.Add(added);

        await Assert
            .That(async () => await session.Lock(api, added, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Guid.NewGuid()), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);
    }

    /// <summary>A transaction that ended no longer holds a lock: the rule reads the session's current one.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetAfterTheTransactionCommittedIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await transaction.Commit(api);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedSessionLocksInsideTheApplicationsTransaction(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);

        scenario.Database.ReturnsRow([("id", Id)]);
        await session.Lock(api, order!, LockMode.UpgradeNoKey);

        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(SelectOrder + " FOR UPDATE");

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(VerifyOrder + " FOR NO KEY UPDATE");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NoneSendsExactlyTheCommandsOfAPlainGetAndNeedsNoTransaction(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.None);
        var hit = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.None);

        await Assert.That(hit).IsSameReferenceAs(loaded);
        await Assert.That(scenario.Database.Commands.Single().Sql).IsEqualTo(SelectOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LockWithNoneDoesNothingWhateverTheEntity(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await session.Lock(api, tracked!, LockMode.None);
        await session.Lock(api, SessionScenario.NewOrder(Guid.NewGuid()), LockMode.None);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    /// <summary>A null identifier fails as it does for the plain <c>Get</c>, and sends nothing.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullIdentifierIsRefusedAsByThePlainGet(SessionApi api)
    {
        var scenario = new SessionScenario(catalog =>
            catalog.Add<PagePersistence, Page, string, PageSnapshot>()
        );

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.Get<Page, string>(api, null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(async () => await session.Get<Page, string>(api, null!, LockMode.Upgrade))
            .Throws<ArgumentNullException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>The mode is validated before the transaction check and whatever the session's state.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUndefinedModeIsRefusedWithoutATransactionAndInADisposedSession(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id), Undefined))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("lockMode");

        await Assert
            .That(async () => await session.Lock(api, order, Undefined))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("lockMode");

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), (LockMode)(-1))
            )
            .Throws<ArgumentOutOfRangeException>();

        await session.DisposeAsync();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id), Undefined))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(async () => await session.Lock(api, order, Undefined))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADisposedSessionRefusesALock(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        await session.DisposeAsync();

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<ObjectDisposedException>();

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Upgrade))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADiscardedSessionRefusesALock(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = SessionScenario.NewOrder(Id);

        await transaction.Rollback(api);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    /// <summary>A cancelled token yields a cancelled task before the identity map is read: even a call that needs no statement.</summary>
    [Test]
    public async Task ACancelledTokenSendsNothingAndCreatesNoCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();
        using var cancelled = new CancellationTokenSource();
        var added = SessionScenario.NewOrder(Guid.NewGuid());

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.GetAsync<Order, OrderId>(OrderId.From(Id));

        session.Add(added);
        await cancelled.CancelAsync();

        var disposed = scenario.Database.StatementsDisposed;

        var identifiers = new[] { OrderId.From(Guid.NewGuid()), OrderId.From(Id), added.Id };

        foreach (var identifier in identifiers)
        {
            await Assert
                .That(async () =>
                    await session.GetAsync<Order, OrderId>(
                        identifier,
                        LockMode.Upgrade,
                        cancelled.Token
                    )
                )
                .Throws<OperationCanceledException>();
        }

        var entities = new[] { order!, added, SessionScenario.NewOrder(Guid.NewGuid()) };

        foreach (var entity in entities)
        {
            await Assert
                .That(async () =>
                    await session.LockAsync(entity, LockMode.Upgrade, cancelled.Token)
                )
                .Throws<OperationCanceledException>();
        }

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(disposed);
    }

    /// <summary>The async twins throw a usage error from the call itself, as the other async members do.</summary>
    [Test]
    public async Task TheAsyncCallsThrowAUsageErrorBeforeReturningATask()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        await Assert
            .That(
                ThrownByTheCall(() =>
                    session.GetAsync<Order, OrderId>(OrderId.From(Id), Undefined).AsTask()
                )
            )
            .IsTypeOf<ArgumentOutOfRangeException>();

        await Assert
            .That(
                ThrownByTheCall(() =>
                    session.GetAsync<Order, OrderId>(OrderId.From(Id), LockMode.Upgrade).AsTask()
                )
            )
            .IsTypeOf<InvalidOperationException>();

        await Assert
            .That(ThrownByTheCall(() => session.LockAsync(order, LockMode.Upgrade).AsTask()))
            .IsTypeOf<InvalidOperationException>();

        await Assert
            .That(ThrownByTheCall(() => session.LockAsync<Order>(null!, LockMode.Upgrade).AsTask()))
            .IsTypeOf<ArgumentNullException>();

        await using var transaction = await session.BeginTransactionAsync();

        await Assert
            .That(ThrownByTheCall(() => session.LockAsync(order, LockMode.Upgrade).AsTask()))
            .IsTypeOf<InvalidOperationException>();
    }

    /// <summary>ADR-0006, Decision 11: a locking call is a statement, refused while another of the session reads.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockingCallWhileAnotherStatementReadsIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var refusals = new List<Exception?>();
        var commandsCreated = new List<int>();
        var reading = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRow(OrderRows.Columns(reading, "draft", null, null));

        HookedOrderPersistence.DuringHydrate = () =>
        {
            commandsCreated.Add(scenario.Database.StatementsDisposed);

            refusals.Add(
                ThrownByTheCall(() =>
                    session.Get<Order, OrderId>(OrderId.From(Guid.NewGuid()), LockMode.Upgrade)
                )
            );

            refusals.Add(
                ThrownByTheCall(() =>
                    session.Get<Order, OrderId>(OrderId.From(Id), LockMode.Upgrade)
                )
            );

            refusals.Add(ThrownByTheCall(() => session.Lock(tracked!, LockMode.Upgrade)));

            refusals.Add(
                ThrownByTheCall(() =>
                    session.GetAsync<Order, OrderId>(OrderId.From(Id), LockMode.Upgrade).AsTask()
                )
            );

            refusals.Add(
                ThrownByTheCall(() =>
                    session
                        .GetAsync<Order, OrderId>(OrderId.From(Guid.NewGuid()), LockMode.Upgrade)
                        .AsTask()
                )
            );

            refusals.Add(
                ThrownByTheCall(() => session.LockAsync(tracked!, LockMode.Upgrade).AsTask())
            );

            commandsCreated.Add(scenario.Database.StatementsDisposed);
        };

        try
        {
            await session.Get<Order, OrderId>(api, OrderId.From(reading));
        }
        finally
        {
            HookedOrderPersistence.DuringHydrate = null;
        }

        await Assert.That(refusals).Count().IsEqualTo(6);

        foreach (var refusal in refusals)
        {
            await Assert.That(refusal).IsTypeOf<InvalidOperationException>();
        }

        // Refused before a command was created: none was disposed while the six calls ran.
        await Assert.That(commandsCreated[1]).IsEqualTo(commandsCreated[0]);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    /// <summary>What starting an asynchronous call throws before it returns its task; null when it returns one.</summary>
    private static Exception? ThrownByTheCall(Func<Task> start)
    {
        try
        {
            _ = start();

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static Exception? ThrownByTheCall(Action call)
    {
        try
        {
            call();

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
