using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A locking call whose statement fails to prepare (a converter, the binder): nothing is sent, the
/// command is disposed, the transaction stays committable because nothing reached the driver, and
/// the async flavour reports the failure through its task, since it throws from the call only for
/// usage errors.
/// </summary>
public sealed class LockPreparationFailureTests
{
    private const string Injected = "Injected converter failure.";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetOfAnUntrackedIdentifierDisposesItsCommandAndLeavesTheTransactionCommittable(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await AssertPreparationFails(scenario, () =>
            session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade).AsTask()
        );

        await transaction.Commit(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockOfATrackedEntityDisposesItsCommandAndLeavesTheTransactionCommittable(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await AssertPreparationFails(scenario, () =>
            session.Lock(api, order!, LockMode.Upgrade).AsTask()
        );

        await AssertPreparationFails(scenario, () =>
            session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade).AsTask()
        );

        await transaction.Commit(api);
    }

    /// <summary>The async twins never throw a preparation failure from the call: the task carries it.</summary>
    [Test]
    public async Task TheAsyncCallsFaultTheirTaskInsteadOfThrowing()
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.GetAsync<Order, OrderId>(OrderId.From(Id));

        HookedOrderPersistence.DuringBindId = () => throw new InvalidOperationException(Injected);

        try
        {
            var untracked = session.GetAsync<Order, OrderId>(
                OrderId.From(Guid.NewGuid()),
                LockMode.Upgrade
            );

            var tracked = session.GetAsync<Order, OrderId>(OrderId.From(Id), LockMode.Upgrade);
            var locked = session.LockAsync(order!, LockMode.Upgrade);

            await Assert.That(untracked.IsFaulted).IsTrue();
            await Assert.That(tracked.IsFaulted).IsTrue();
            await Assert.That(locked.IsFaulted).IsTrue();

            await Assert.That(async () => await untracked).Throws<InvalidOperationException>();
            await Assert.That(async () => await tracked).Throws<InvalidOperationException>();
            await Assert.That(async () => await locked).Throws<InvalidOperationException>();
        }
        finally
        {
            HookedOrderPersistence.DuringBindId = null;
        }
    }

    private static async Task AssertPreparationFails(SessionScenario scenario, Func<Task> call)
    {
        var commands = scenario.Database.Commands.Count;
        var disposed = scenario.Database.StatementsDisposed;

        HookedOrderPersistence.DuringBindId = () => throw new InvalidOperationException(Injected);

        try
        {
            await Assert.That(call).Throws<InvalidOperationException>().WithMessage(Injected);
        }
        finally
        {
            HookedOrderPersistence.DuringBindId = null;
        }

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(disposed + 1);
    }
}
