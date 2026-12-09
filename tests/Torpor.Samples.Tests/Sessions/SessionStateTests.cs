using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using TUnit.Core;

namespace Torpor.Samples.Tests.Sessions;

public sealed class SessionStateTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingAFaultedSessionReportsClosed(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await transaction.Rollback(api);

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
        await Assert.That(session.IsDirty).Throws<InvalidOperationException>();

        if (api == SessionApi.Sync)
        {
            session.Dispose();
        }
        else
        {
            await session.DisposeAsync();
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
        await Assert.That(session.IsDirty).Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposalClosesTheSessionAndDirtyCheckingThrows(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        if (api == SessionApi.Sync)
        {
            session.Dispose();
        }
        else
        {
            await session.DisposeAsync();
        }

        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
        await Assert.That(session.IsDirty).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task AUsageErrorDoesNotFaultTheSession()
    {
        var scenario = new SessionScenario();
        using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Get<Order, Guid>(Guid.NewGuid()))
            .Throws<InvalidOperationException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task ALostConnectionLeavesIdentityMapHitsAndAddUsable()
    {
        var scenario = new SessionScenario();
        var id = Guid.NewGuid();

        using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Orders.OrderRows.Columns(id, "draft", null, null));

        var loaded = session.Get<Order, OrderId>(OrderId.From(id))!;

        // The fake becomes broken only on the next command; the connection is then known lost.
        scenario.Database.FailsCommand(breaksConnection: true);

        await Assert
            .That(() => session.Get<Order, OrderId>(OrderId.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(session.Get<Order, OrderId>(OrderId.From(id))).IsSameReferenceAs(loaded);

        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        await Assert.That(session.IsDirty()).IsTrue();
    }
}
