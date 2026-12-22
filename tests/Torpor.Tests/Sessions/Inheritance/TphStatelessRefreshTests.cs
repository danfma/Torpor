using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>A stateless session refreshes an instance through its subtype (ADR-0034, Section 3.4).</summary>
public sealed class TphStatelessRefreshTests
{
    [Test]
    [Arguments(SessionApi.Sync, LockMode.None)]
    [Arguments(SessionApi.Async, LockMode.None)]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    public async Task RefreshOfASubtypeReadsItsRow(SessionApi api, LockMode lockMode)
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(PaymentQueryWorld.Card(id));
        await using var session = world.Factory.OpenStatelessSession();
        var card = session.Query<CardPayment>().UniqueResult()!;
        using var transaction = lockMode == LockMode.None ? null : await session.Begin(api);

        world.Rows[0] = PaymentQueryWorld.Card(id, 25m);
        await session.Refresh(api, card, lockMode);

        await Assert.That(card.Amount).IsEqualTo(25m);

        await Assert
            .That(world.Texts[^1].Contains("FOR UPDATE"))
            .IsEqualTo(lockMode != LockMode.None);
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.None)]
    [Arguments(SessionApi.Async, LockMode.None)]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    public async Task RefreshOfASubtypeRefusesARowOfASiblingClass(SessionApi api, LockMode lockMode)
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(PaymentQueryWorld.Card(id));
        await using var session = world.Factory.OpenStatelessSession();
        var card = session.Query<CardPayment>().UniqueResult()!;
        using var transaction = lockMode == LockMode.None ? null : await session.Begin(api);

        world.Rows[0] = PaymentQueryWorld.Wire(id, 25m);

        await Assert
            .That(async () => await session.Refresh(api, card, lockMode))
            .Throws<WrongClassException>();

        await Assert.That(card.Amount).IsEqualTo(10m);
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.None)]
    [Arguments(SessionApi.Async, LockMode.None)]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    public async Task RefreshOfASubtypeReportsAMissingRow(SessionApi api, LockMode lockMode)
    {
        var world = new PaymentQueryWorld();
        world.Rows.Add(PaymentQueryWorld.Card(Guid.NewGuid()));
        await using var session = world.Factory.OpenStatelessSession();
        var card = session.Query<CardPayment>().UniqueResult()!;
        using var transaction = lockMode == LockMode.None ? null : await session.Begin(api);

        world.Rows.Clear();

        await Assert
            .That(async () => await session.Refresh(api, card, lockMode))
            .Throws<ObjectNotFoundException>();
    }
}
