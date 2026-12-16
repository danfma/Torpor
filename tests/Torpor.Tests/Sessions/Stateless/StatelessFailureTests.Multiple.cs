using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Stateless;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The failure table of ADR-0033, Decision 3, for a multiple call: the call counts as one write, and
/// the implicit transaction a call outside any transaction opens is the session's to end, so a failure
/// rolls it back and leaves a known outcome, whatever the provider batches.
/// </summary>
public sealed partial class StatelessFailureTests
{
    [Test]
    [MatrixDataSource]
    public async Task AUsageErrorOfAMultipleCallSendsNothingAndLeavesTheTransactionCommittable(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Refusal.NullElement, Refusal.NothingToUpdate, Refusal.KeyOwningChild)]
            Refusal refusal
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        await using var scene = await StatelessScene.Open(world, place, api);

        var failure = await Capture(async () => await Refuse(scene.Session, api, refusal));

        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.GetType()).IsEqualTo(Expected(refusal));
        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await scene.AssertCommittable(api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AClientFailureBeforeAnythingIsSentLeavesNothingSentAndTheSessionOpen(
        [Matrix(WriteBatching.InTransaction, WriteBatching.Atomic)] WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        // The third element fails to bind: a batch is prepared whole before it is sent.
        world.Binder.FailsOnParameter = (2 * ParametersOf(many)) + 1;

        await Assert
            .That(async () => await scene.Session.Run(api, many, crates))
            .Throws<FormatException>();

        await Assert.That(world.Texts).IsEmpty();
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await scene.AssertCommittable(api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AClientFailureAfterTheFirstStatementWasSentUndoesItAndCountsAsAFailureInsideATransaction(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        // No batches: each statement is sent as it is bound, so the second one's failure to bind
        // follows a statement that reached the server.
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        world.AfterSend = () => world.Binder.FailsNext = true;

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, crates))
            .Throws<FormatException>();

        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await scene.AssertSettled(Known(place), api);
        await Assert
            .That(world.Driver.Rollbacks)
            .IsEqualTo(place == StatelessPlace.Outside ? 1 : 0);
    }

    [Test]
    [MatrixDataSource]
    public async Task AMultipleWriteTheServerRejectedAppliedNothingAndLeavesEveryInstanceAsItWas(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;

        await Assert
            .That(async () => await scene.Session.Run(api, many, crates))
            .Throws<System.Data.Common.DbException>();

        await scene.AssertSettled(Known(place), api);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await AssertUndone(world, place, many, batching);
    }

    [Test]
    [MatrixDataSource]
    public async Task AStaleRowInTheMiddleUndoesTheOthersAndLeavesEveryInstanceAsItWas(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching) { AffectedAt = n => n == 2 ? 0 : 1 };
        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        await Assert
            .That(async () => await scene.Session.Run(api, many, crates))
            .Throws<StaleObjectStateException>();

        await scene.AssertSettled(Known(place), api);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await AssertUndone(world, place, many, batching);
    }

    [Test]
    [MatrixDataSource]
    public async Task AStaleRowIsNamedByItsOwnIdentifierWhereverItIs(
        [Matrix(1, 2, 3)] int position,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching)
        {
            AffectedAt = n => n == position ? 0 : 1,
        };
        await using var session = world.Open();

        var failure = await Capture(async () =>
            await session.Run(api, many, StatelessInventory.Crates(3))
        );

        await Assert.That(failure).IsTypeOf<StaleObjectStateException>();
        await Assert.That(((StaleObjectStateException)failure!).Identifier).IsEqualTo(position);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnAtomicBatchWhoseOutcomeIsUnknownMayHaveBeenApplied(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var totes = StatelessInventory.Totes(2);

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await scene.Session.InsertMultiple(api, totes))
            .Throws<TimeoutException>();

        await scene.AssertSettled(SessionState.Faulted, rollbackOnly: false, api);
        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([7u, 8u], CollectionOrdering.Matching);
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailureWhoseOutcomeIsUnknownIsUndoneByTheImplicitTransactionThatRolledBack(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        // Whatever an insert in an atomic batch leaves, every other call here ran in a transaction of
        // its own, and its rollback is the outcome: nothing was applied.
        var inTransaction = many != ManyWrites.Insert || batching != WriteBatching.Atomic;
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var crates = StatelessInventory.Crates(3);

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await scene.Session.Run(api, many, crates))
            .Throws<TimeoutException>();

        await Assert
            .That(scene.Session.State)
            .IsEqualTo(inTransaction ? SessionState.Open : SessionState.Faulted);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(inTransaction ? 1 : 0);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailedRollbackOfTheImplicitTransactionFaultsTheSessionAndKeepsTheOriginalFailure(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;
        world.Driver.FailsRollback = true;

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, StatelessInventory.Crates(3)))
            .Throws<TimeoutException>();

        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnUnknownOutcomeInsideATransactionMakesItRollbackOnlyOrFaultsTheSuppliedSession(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(StatelessPlace.OwnTransaction, StatelessPlace.Supplied)] StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, StatelessInventory.Crates(3)))
            .Throws<TimeoutException>();

        await scene.AssertSettled(Unknown(place), api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AProviderThatReportsNoRowCountLeavesNoUnknownOutcomeWhenTheImplicitTransactionRolledBack(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching) { Affected = -1 };
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var crates = StatelessInventory.Crates(3);

        await Assert
            .That(async () => await scene.Session.Run(api, many, crates))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AProviderThatReportsNoRowCountFaultsTheSessionWhenTheRollbackFailed(
        SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction) { Affected = -1 };
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);

        world.Driver.FailsRollback = true;

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, StatelessInventory.Crates(3)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [MatrixDataSource]
    public async Task AProviderThatReportsNoRowCountInsideATransactionIsAnUnknownOutcome(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(StatelessPlace.OwnTransaction, StatelessPlace.Supplied)] StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching) { Affected = -1 };
        await using var scene = await StatelessScene.Open(world, place, api);

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, StatelessInventory.Crates(3)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await scene.AssertSettled(Unknown(place), api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AMultipleWriteThatAppliedAndReturnedNoGeneratedVersionIsUndoneWhenATransactionCanUndoIt(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(ManyWrites.Insert, ManyWrites.Update)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var totes = StatelessInventory.Totes(3);

        // The second write of the call returns no version.
        world.Driver.Returned.AddRange([100u, null, 102u]);

        await Assert
            .That(async () => await scene.Session.Run(api, many, totes))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([7u, 8u, 9u], CollectionOrdering.Matching);

        // An insert in an atomic batch applied on its own and cannot be undone; everything else
        // outside a transaction was rolled back, so its outcome is known.
        var applied =
            place == StatelessPlace.Outside
            && batching == WriteBatching.Atomic
            && many == ManyWrites.Insert;

        await scene.AssertSettled(
            place == StatelessPlace.Outside
                ? new Settled(applied ? SessionState.Faulted : SessionState.Open, false)
                : Unknown(place),
            api
        );
        await Assert
            .That(world.Driver.Rollbacks)
            .IsEqualTo(place == StatelessPlace.Outside && !applied ? 1 : 0);
    }

    [Test]
    [MatrixDataSource]
    public async Task AMultipleWriteThatAppliedButCouldNotBeAcceptedCannotBeTrusted(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(failsVersions: true, batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        VersionFailures.Arm(VersionStep.Advance);

        // The stateful session's rule: the cause of a failure to accept is wrapped.
        var failure = await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, crates))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(failure!.InnerException).IsTypeOf<FormatException>();

        await scene.AssertSettled(
            place == StatelessPlace.Outside
                ? new Settled(SessionState.Faulted, false)
                : Unknown(place),
            api
        );

        // The implicit transaction is committed before the writes are accepted: it was committed,
        // and nothing was rolled back for the failure to accept.
        await Assert.That(world.Driver.Commits).IsEqualTo(place == StatelessPlace.Outside ? 1 : 0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailedCommitOfTheImplicitTransactionFaultsTheSessionAndAcceptsNothing(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var crates = StatelessInventory.Crates(3);

        world.Driver.FailsCommit = true;

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, crates))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("commit");

        // Committed before accepted: the commit that failed accepted nothing.
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailedCommitStoresNoGeneratedVersion(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(ManyWrites.Insert, ManyWrites.Update)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var totes = StatelessInventory.Totes(3);

        world.Driver.FailsCommit = true;
        world.Driver.Returned.AddRange([100u, 101u, 102u]);

        await Assert
            .That(async () => await scene.Session.Run(api, many, totes))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("commit");

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([7u, 8u, 9u], CollectionOrdering.Matching);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARejectedWriteWhoseRollbackFailedFaultsTheSessionAndKeepsTheRejection(
        SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;
        world.Driver.FailsRollback = true;

        await Assert
            .That(async () => await scene.Session.DeleteMultiple(api, StatelessInventory.Crates(2)))
            .Throws<System.Data.Common.DbException>();

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task ACancelledTokenReturnsACancelledTaskAndSendsFillsAndHoldsNothing()
    {
        var world = new StatelessWorld(tenanted: true, batching: WriteBatching.Atomic);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<TenantBasket>();
        using var cancelled = new CancellationTokenSource();
        var baskets = new[] { TenantBasket.Create(1), TenantBasket.Create(2) };

        await cancelled.CancelAsync();

        var insert = session.InsertMultipleAsync(baskets, cancelled.Token);
        var update = session.UpdateMultipleAsync(baskets, cancelled.Token);
        var delete = session.DeleteMultipleAsync(baskets, cancelled.Token);

        await Assert.That(insert.IsCanceled).IsTrue();
        await Assert.That(update.IsCanceled).IsTrue();
        await Assert.That(delete.IsCanceled).IsTrue();
        await Assert.That(baskets.All(basket => basket.Tenant == Guid.Empty)).IsTrue();
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    public async Task ACancellationWhileTheStatementsRunRollsTheImplicitTransactionBackAndHoldsNothing()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        using var cancelling = new CancellationTokenSource();
        var crates = StatelessInventory.Crates(3);

        // The first statement ran; the token is cancelled before the second is sent.
        world.Driver.OnExecute = () => cancelling.Cancel();

        await Assert
            .That(async () => await session.UpdateMultipleAsync(crates, cancelling.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([5, 7, 9], CollectionOrdering.Matching);
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    public enum Refusal
    {
        NullElement,
        NothingToUpdate,
        KeyOwningChild,
    }

    private static ValueTask Refuse(IStatelessSession session, SessionApi api, Refusal refusal) =>
        refusal switch
        {
            Refusal.NullElement => session.InsertMultiple(
                api,
                new[] { new Crate(1, "one"), null!, new Crate(3, "three") }
            ),
            Refusal.NothingToUpdate => session.UpdateMultiple(
                api,
                new[] { new Marker(1), new Marker(2) }
            ),
            _ => session.InsertMultiple(api, new[] { new Cargo(1, "one"), new Cargo(2, "two") }),
        };

    private static Type Expected(Refusal refusal) =>
        refusal == Refusal.NullElement
            ? typeof(ArgumentException)
            : typeof(InvalidOperationException);

    private static int ParametersOf(ManyWrites many) =>
        many switch
        {
            ManyWrites.Insert => 4,
            ManyWrites.Update => 5,
            _ => 2,
        };

    private static async ValueTask<Exception?> Capture(Func<ValueTask> call)
    {
        try
        {
            await call();

            return null;
        }
        catch (Exception failure)
        {
            return failure;
        }
    }

    /// <summary>What an undone multiple call left on the driver: a rollback by the call, and never a commit.</summary>
    private static async ValueTask AssertUndone(
        StatelessWorld world,
        StatelessPlace place,
        ManyWrites many,
        WriteBatching batching
    )
    {
        // Only a call outside a transaction opens one of its own; an insert in an atomic batch is its
        // own transaction in the server, so the session has nothing to roll back.
        var rolledBack =
            place == StatelessPlace.Outside
            && (many != ManyWrites.Insert || batching != WriteBatching.Atomic);

        await Assert.That(world.Driver.Rollbacks).IsEqualTo(rolledBack ? 1 : 0);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }
}
