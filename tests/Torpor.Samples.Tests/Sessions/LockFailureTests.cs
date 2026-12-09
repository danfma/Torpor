using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// What a failed lock does to the session (ADR-0020, Decision 7): the driver's exception surfaces
/// unchanged, and it, like a stale lock, makes an owned transaction rollback-only and discards a
/// session over a supplied one.
/// </summary>
public sealed class LockFailureTests
{
    private const string RollbackOnly =
        "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it.";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid OtherId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockWaitFailureOfAReadSurfacesUnchangedAndMakesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var failure = new FakeDbException("could not obtain lock on row", "55P03");

        scenario.Database.FailsCommand(failure: failure);

        var thrown = await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.UpgradeNoWait)
            )
            .Throws<FakeDbException>();

        await Assert.That(thrown).IsSameReferenceAs(failure);
        await AssertRollbackOnly(transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockWaitFailureOfATrackedEntityMakesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.FailsCommand(
            failure: new FakeDbException("canceling statement due to lock timeout", "55P03")
        );

        await Assert
            .That(async () => await session.Lock(api, order!, LockMode.Upgrade))
            .Throws<FakeDbException>();

        await AssertRollbackOnly(transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockWaitFailureDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, supplied) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.FailsCommand(
            failure: new FakeDbException("could not obtain lock on row", "55P03")
        );

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.UpgradeNoWait)
            )
            .Throws<FakeDbException>();

        await AssertDiscarded(session, api);
        await Assert.That(supplied.Rollbacks).IsEqualTo(0);
    }

    /// <summary>
    /// Nothing was written, but the session holds an instance it knows is stale: the plain
    /// <c>Get</c> still answers from memory, and the transaction can only be rolled back.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleLockedGetMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsNoRow();

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<StaleObjectStateException>();

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(order);

        await AssertRollbackOnly(transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleLockMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsNoRow();

        await Assert
            .That(async () => await session.Lock(api, order!, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await AssertRollbackOnly(transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleLockedGetDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, supplied) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));
        scenario.Database.ReturnsNoRow();

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<StaleObjectStateException>();

        await AssertDiscarded(session, api);
        await Assert.That(supplied.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleLockDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsNoRow();

        await Assert
            .That(async () => await session.Lock(api, order!, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await AssertDiscarded(session, api);
    }

    /// <summary>A refusal that sends nothing is a usage error: the transaction stays committable.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefusedLockOfAnUntrackedInstanceLeavesTheTransactionCommittable(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>();

        await transaction.Commit(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    private static async Task AssertRollbackOnly(ISessionTransaction transaction, SessionApi api) =>
        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);

    private static async Task AssertDiscarded(ISession session, SessionApi api) =>
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(OtherId)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
}
