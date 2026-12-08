using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A get whose query fails to prepare (the binder, a converter): nothing is sent, the command is
/// disposed, and the async flavour reports the failure through its task, since it throws from the
/// call only for usage errors.
/// </summary>
public sealed class GetPreparationFailureTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task ASyncGetThrowsAndDisposesTheCommand()
    {
        var scenario = new SessionScenario(binder: new FailingBinder());
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Get<Order, OrderId>(OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected bind failure.");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    [Test]
    public async Task AnAsyncGetFaultsItsTaskAndDisposesTheCommand()
    {
        var scenario = new SessionScenario(binder: new FailingBinder());
        await using var session = scenario.Factory.OpenSession();

        var pending = session.GetAsync<Order, OrderId>(OrderId.From(Id));

        await Assert.That(pending.IsFaulted).IsTrue();

        await Assert
            .That(async () => await pending)
            .Throws<InvalidOperationException>()
            .WithMessage("Injected bind failure.");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    [Test]
    public async Task AnAsyncGetWithFetchFaultsItsTaskWhenTheIdentifierBindingFails()
    {
        var scenario = new SessionScenario(binder: new FailingBinder());
        await using var session = scenario.Factory.OpenSession();

        var pending = session.GetAsync(OrderId.From(Id), OrderAssociations.Lines);

        await Assert.That(pending.IsFaulted).IsTrue();

        await Assert
            .That(async () => await pending)
            .Throws<InvalidOperationException>()
            .WithMessage("Injected bind failure.");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }
}
