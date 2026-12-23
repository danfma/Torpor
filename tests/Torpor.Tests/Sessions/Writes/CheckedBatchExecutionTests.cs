using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Failures;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;
using AtomicBatch = Torpor.Sessions.Writes.AtomicBatch<Torpor.Sessions.Tracking.PendingWriteCursor>;
using BatchInTransaction = Torpor.Sessions.Writes.BatchInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using WriteExecution = Torpor.Sessions.Writes.WriteExecution<Torpor.Sessions.Tracking.PendingWriteCursor>;

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// What the executions do with the pooled array of <see cref="BatchWriteChecks"/> (benchmark note
/// 0014): a stale write and a failing driver surface the same exceptions as before and a later
/// batch still verifies its own writes, and a batch run while another is being verified never
/// shares its array (the test that catches an array returned twice). The pool itself is not
/// observed: that the array goes back on a failure path is established by reading, not by a test.
/// </summary>
public sealed class CheckedBatchExecutionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaleWriteInABatchInATransactionThrowsAndALaterBatchVerifiesItsOwnWrites(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver
        {
            SupportsBatches = true,
            BatchAffectedFor = command => command.CommandText == "stale" ? 0 : 1,
        };

        var tracker = new CheckedTracker(count: 3) { StaleIndex = 1 };

        var stale = await Assert
            .That(async () => await Run(BatchInTransaction.Instance, driver, tracker, asynchronous))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo(1);

        var later = new CheckedTracker(count: 3);

        await Run(BatchInTransaction.Instance, driver, later, asynchronous);

        await Assert.That(later.Verified).IsEquivalentTo([0, 1, 2], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADriverFailureInTheMiddleOfABatchRethrowsTheOriginalAndALaterBatchStillVerifies(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { SupportsBatches = true, FailsExecute = true };

        var failure = await Assert
            .That(async () =>
                await Run(
                    BatchInTransaction.Instance,
                    driver,
                    new CheckedTracker(count: 2),
                    asynchronous
                )
            )
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");

        driver.FailsExecute = false;

        var later = new CheckedTracker(count: 2);

        await Run(BatchInTransaction.Instance, driver, later, asynchronous);

        await Assert.That(later.Verified).IsEquivalentTo([0, 1], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADriverFailureInAnAtomicBatchRethrowsTheOriginalAndALaterBatchStillRuns(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { SupportsBatches = true, FailsExecute = true };

        var failure = await Assert
            .That(async () =>
                await Run(
                    AtomicBatch.Instance,
                    driver,
                    new CheckedTracker(count: 2, checksRows: false),
                    asynchronous
                )
            )
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");

        driver.FailsExecute = false;

        await Run(
            AtomicBatch.Instance,
            driver,
            new CheckedTracker(count: 2, checksRows: false),
            asynchronous
        );

        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    public async Task ABatchRunWhileAnotherIsBeingVerifiedDoesNotShareItsArray()
    {
        var driver = new ScriptedDriver { SupportsBatches = true };

        // Leaves the array of a finished batch in the pool, which a second return would duplicate.
        await Run(BatchInTransaction.Instance, driver, new CheckedTracker(count: 2), false);

        var inner = new CheckedTracker(count: 1);
        var outer = new CheckedTracker(count: 3);

        outer.DuringVerification = () =>
            Run(BatchInTransaction.Instance, driver, inner, false).GetAwaiter().GetResult();

        await Run(BatchInTransaction.Instance, driver, outer, false);

        await Assert.That(inner.Verified).IsEquivalentTo([0], CollectionOrdering.Matching);
        await Assert.That(outer.Verified).IsEquivalentTo([0, 1, 2], CollectionOrdering.Matching);
    }

    private static async Task Run(
        WriteExecution execution,
        ScriptedDriver driver,
        CheckedTracker tracker,
        bool asynchronous
    )
    {
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var target = new Target(connection);
        var order = new FlushOrder();

        order.Place(tracker);

        var writes = new PendingWriteCursor(order);
        var first = writes.Next();

        if (asynchronous)
        {
            await execution.ExecuteAsync(target, writes, first, CancellationToken.None);

            return;
        }

        execution.Execute(target, ref writes, first);
    }

    private sealed class Target(SessionConnection connection) : IWriteTarget
    {
        public SessionConnection Connection => connection;

        public IParameterBinder Binder { get; } = new NoopBinder();

        public ImplicitTransaction ImplicitTransaction { get; } = new(connection, static () => { });

        public AutocommitOutcome Autocommit { get; } =
            new(connection, SqlStateFailureClassifier.Instance, static () => { });

        public void BeforeSend() { }
    }

    /// <summary>A tracker with <c>count</c> pending writes, which records the ones it was asked to verify: updates, which are always checked, or inserts, which never are.</summary>
    private sealed class CheckedTracker(int count, bool checksRows = true) : EntityTracker(0)
    {
        public int StaleIndex { get; init; } = -1;

        public Action? DuringVerification { get; set; }

        public List<int> Verified { get; } = [];

        private WriteKind Kind => checksRows ? WriteKind.Update : WriteKind.Insert;

        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start) =>
            kind == Kind && start < count ? new PendingWrite(this, start, Kind, default) : default;

        public override bool HasWrite(WriteKind kind, int start) => kind == Kind && start < count;

        public override void VerifyAffected(in PendingWrite write, int affected)
        {
            if (write.Index == StaleIndex)
            {
                throw new StaleObjectStateException(typeof(CheckedTracker), write.Index);
            }

            Verified.Add(write.Index);

            if (write.Index == 0)
            {
                DuringVerification?.Invoke();
            }
        }

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => write.Index == StaleIndex ? "stale" : "WRITE";

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
