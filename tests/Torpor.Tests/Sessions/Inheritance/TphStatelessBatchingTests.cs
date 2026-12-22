using System;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Stateless;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>
/// What a stateless write of a hierarchy leaves behind for the next call, and how a call of several
/// concrete types is sent and fails (ADR-0034, §3.4).
/// </summary>
public sealed class TphStatelessBatchingTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedCallLeavesNothingBehindForAHomogeneousOne(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        Payment[] mixed = [Card(), Card(), Wire()];
        Payment[] homogeneous = [Card(), Card()];

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        var source = ((StatelessSession)session).WritesOf<Payment>();

        await session.UpdateMultiple(api, mixed);

        await Assert.That(source.IsIdle).IsTrue();

        world.Texts.Clear();

        await session.UpdateMultiple(api, homogeneous);

        await Assert.That(world.Texts.Count).IsEqualTo(1);
        await Assert.That(world.Texts[0]).Contains("unnest");
        await Assert.That(source.IsIdle).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATypeRejectedInAMixedBatchIsNotTriedAsColumnArraysAgain(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var rejected = false;

        // The first execution is the column-array update of the plain cards: the driver rejects it.
        world.Driver.OnExecute = () =>
        {
            if (!rejected)
            {
                rejected = true;

                throw new NotSupportedException("arrays are not enabled for this type");
            }
        };

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        await session.UpdateMultiple<Payment>(api, [Card(), Card(), Credit(), Credit()]);
        world.Texts.Clear();
        await session.UpdateMultiple<Payment>(api, [Card(), Card(), Credit(), Credit()]);

        var columnArrayUpdates = world.Texts.FindAll(text => text.Contains("unnest"));

        await Assert.That(columnArrayUpdates.Count).IsEqualTo(1);
        await Assert.That(columnArrayUpdates[0]).Contains("installments");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WithoutBatchingAMixedUpdateSendsOneCommandPerElement(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.None, unnestUpdates: true);
        Payment[] batch = [Card(), Card(), Credit(), Credit()];

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(world.Texts.Count).IsEqualTo(4);
        await Assert.That(world.Texts.Any(text => text.Contains("unnest"))).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeCollectionThatReportsAWrongCountIsRefused(SessionApi api)
    {
        var world = new StatelessWorld();
        var cards = new PureList<CardPayment>([Card(), Card()], reported: 3);

        using var session = world.Open();

        await Assert
            .That(async () => await session.UpdateMultiple(api, cards))
            .Throws<InvalidOperationException>();

        await Assert.That(world.Texts).IsEmpty();
    }

    // No mapped hierarchy refuses a kind of write, so an undefined kind stands for the refusal.
    [Test]
    public async Task ARefusedSubtypeOperationNeverReadsTheCallersCount()
    {
        var world = new StatelessWorld();
        var cards = new CountWatched<CardPayment>([Card()]);

        using var session = world.Open();

        var root = (StatelessWrites<Payment>)((StatelessSession)session).WritesOf<Payment>();
        var admission = new SubtypeStatelessAdmission<Payment, CardPayment>(root);

        await Assert
            .That(() => admission.TryBeginMany((WriteKind)byte.MaxValue, cards, out _))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(cards.CountReads).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefusedSingleUpdateOfAHierarchyLeavesTheSourceIdle(SessionApi api)
    {
        var world = new StatelessWorld();
        Payment unmapped = new CryptoPayment(Guid.NewGuid(), 1m, "0xdead");

        using var session = world.Open();

        var source = ((StatelessSession)session).WritesOf<Payment>();

        await Assert
            .That(async () => await session.Update(api, unmapped))
            .Throws<InvalidOperationException>();

        await Assert.That(source.IsIdle).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAtomicMixedInsertIsOneBatchWithNoTransactionOfItsOwn(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        Payment[] batch = [Card(), Wire()];

        using var session = world.Open();

        await session.InsertMultiple(api, batch);

        await Assert.That(world.Driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync, WriteBatching.None, 2)]
    [Arguments(SessionApi.Async, WriteBatching.None, 2)]
    [Arguments(SessionApi.Sync, WriteBatching.InTransaction, 1)]
    [Arguments(SessionApi.Async, WriteBatching.InTransaction, 1)]
    public async Task AFailedMixedInsertRollsItsTransactionBack(
        SessionApi api,
        WriteBatching batching,
        int failingExecution
    )
    {
        var world = new StatelessWorld(batching: batching);
        Payment[] batch = [Card(), Wire()];

        FailExecution(world, failingExecution);

        using var session = world.Open();

        await Assert
            .That(async () => await session.InsertMultiple(api, batch))
            .Throws<DbException>();

        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedUpdateThatFailsOnItsSecondTypeRollsBack(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        Payment[] batch = [Card(), Card(), Credit(), Credit()];

        world.ReturnsOrdinals(1, 2);
        FailExecution(world, 2);

        using var session = world.Open();

        await Assert
            .That(async () => await session.UpdateMultiple(api, batch))
            .Throws<DbException>();

        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(batch.All(payment => payment.Version == 1)).IsTrue();
    }

    private static void FailExecution(StatelessWorld world, int failing)
    {
        var executions = 0;

        world.Driver.OnExecute = () =>
        {
            if (++executions == failing)
            {
                throw StatelessWorld.Rejected();
            }
        };
    }

    private static CardPayment Card() => new(Guid.NewGuid(), 10m, "1111");

    private static CreditCardPayment Credit() => new(Guid.NewGuid(), 20m, "2222", 3);

    private static WirePayment Wire() => new(Guid.NewGuid(), 30m, "DE89");
}
