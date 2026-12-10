using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Sessions;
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
            .WithMessageContaining(NotTracked);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Guid.NewGuid()), LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotTracked);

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
