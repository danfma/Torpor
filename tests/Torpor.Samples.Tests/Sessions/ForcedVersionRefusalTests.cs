using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Binders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// What <c>LockMode.Force</c> refuses (ADR-0020, Amendment 4), always before any statement: no
/// transaction, an entity without a version, a <c>Get</c> of an identifier the session does not
/// track, an entity the session does not track, and a criteria.
/// </summary>
public sealed class ForcedVersionRefusalTests
{
    private const string Unversioned =
        "has none: lock it with LockMode.Upgrade or LockMode.UpgradeNoKey";

    private const string NotLoaded = "applies to an entity the session already loaded";

    private const string Altered = "was altered";

    private const string ForceAdvice =
        "Get it in this session with LockMode.Upgrade, then Lock(entity, LockMode.Force)";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WithoutATransactionEveryEntryPointIsRefusedBeforeAnyStatement(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var added = SessionScenario.NewOrder(Id);

        session.Add(added);

        await Assert
            .That(async () => await session.Lock(api, added, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityWithoutAVersionIsRefusedAndSendsNothing(SessionApi api)
    {
        var scenario = new SessionScenario(catalog =>
            catalog.Add<PagePersistence, Page, string, PageSnapshot>()
        );

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = await session.Get<Page, string>(api, "about");

        await Assert
            .That(async () => await session.Lock(api, page!, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Unversioned);

        await Assert
            .That(async () => await session.Get<Page, string>(api, "about", LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Unversioned);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetOfAnIdentifierTheSessionDoesNotTrackIsRefusedAndSendsNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotLoaded);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInstanceTheSessionDoesNotTrackIsRefusedAndSendsNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert
            .That(async () => await session.Lock(api, SessionScenario.NewOrder(Id), LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(ForceAdvice);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Guid.NewGuid()), LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(ForceAdvice);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ACriteriaRefusesTheModeWhereverItIsSet()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var plain = session.Query<Order>();
        var locked = plain.SetLockMode(LockMode.Upgrade);

        await Assert
            .That(() => plain.SetLockMode(LockMode.Force))
            .Throws<ArgumentOutOfRangeException>()
            .WithMessageContaining("not to a query")
            .And.WithParameterName("lockMode");

        await Assert
            .That(() => locked.SetLockMode(LockMode.Force))
            .Throws<ArgumentOutOfRangeException>()
            .WithMessageContaining("not to a query")
            .And.WithParameterName("lockMode");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullEntityIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Lock<Order>(api, null!, LockMode.Force))
            .Throws<ArgumentNullException>();
    }

    /// <summary>The async twins throw a usage error from the call itself, as the other locking members do.</summary>
    [Test]
    public async Task TheAsyncCallsThrowAUsageErrorBeforeReturningATask()
    {
        var scenario = new SessionScenario(catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            catalog.Add<PagePersistence, Page, string, PageSnapshot>();
        });

        await using var session = scenario.Factory.OpenSession();

        await using var transaction = await session.BeginTransactionAsync();

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = (await session.GetAsync<Page, string>("about"))!;

        await Assert
            .That(
                ThrownByTheCall(() =>
                    session.GetAsync<Order, OrderId>(OrderId.From(Id), LockMode.Force).AsTask()
                )
            )
            .IsTypeOf<InvalidOperationException>();

        await Assert
            .That(ThrownByTheCall(() => session.LockAsync(page, LockMode.Force).AsTask()))
            .IsTypeOf<InvalidOperationException>();

        await Assert
            .That(
                ThrownByTheCall(() =>
                    session.LockAsync(SessionScenario.NewOrder(Id), LockMode.Force).AsTask()
                )
            )
            .IsTypeOf<InvalidOperationException>();
    }

    /// <summary>The statement binds the entity's current key, so an altered one would increment another row: refused as the flush refuses it.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACounterEntityWhoseIdentifierWasAlteredIsRefusedAndSendsNothing(
        SessionApi api
    )
    {
        var scenario = BinderScenario.Open();
        var altered = BinderScenario.OtherBinderId;

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BinderScenario.BinderRow(BinderScenario.BinderId, 2));

        var binder = (await session.Get<Binder, Guid>(api, BinderScenario.BinderId))!;

        binder.ChangeIdTo(altered);

        await Assert
            .That(async () => await session.Lock(api, binder, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Altered);

        await Assert
            .That(async () =>
                await session.Get<Binder, Guid>(api, BinderScenario.BinderId, LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Altered);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(binder.Version).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminEntityWhoseIdentifierWasAlteredIsRefusedAndSendsNothing(SessionApi api)
    {
        var scenario = new SessionScenario(catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("title", "Roadmap"), ("xmin", 41u)]);

        var board = (await session.Get<Board, Guid>(api, Id))!;

        board.ChangeIdTo(Guid.NewGuid());

        await Assert
            .That(async () => await session.Lock(api, board, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Altered);

        await Assert
            .That(async () => await session.Get<Board, Guid>(api, Id, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Altered);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(board.RowVersion).IsEqualTo(41u);
    }

    /// <summary>The other modes keep the advice that suits them: Get the entity here with the mode.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheOtherModesKeepTheirOwnAdviceForAnUntrackedInstance(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("with the lock mode");
    }

    /// <summary>ADR-0006, Decision 11: a statement is refused while another of the session reads, before a command is created.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AForceWhileAnotherStatementReadsIsRefusedBeforeAnySql(SessionApi api)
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
                ThrownByTheCall(() => session.Get<Order, OrderId>(OrderId.From(Id), LockMode.Force))
            );

            refusals.Add(ThrownByTheCall(() => session.Lock(tracked!, LockMode.Force)));

            refusals.Add(
                ThrownByTheCall(() =>
                    session.GetAsync<Order, OrderId>(OrderId.From(Id), LockMode.Force).AsTask()
                )
            );

            refusals.Add(
                ThrownByTheCall(() => session.LockAsync(tracked!, LockMode.Force).AsTask())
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

        await Assert.That(refusals).Count().IsEqualTo(4);

        foreach (var refusal in refusals)
        {
            await Assert.That(refusal).IsTypeOf<InvalidOperationException>();
        }

        // Refused before a command was created: none was disposed while the four calls ran.
        await Assert.That(commandsCreated[1]).IsEqualTo(commandsCreated[0]);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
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
}
