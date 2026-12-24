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
using AutocommitStatement = Torpor.Sessions.Writes.AutocommitStatement<Torpor.Sessions.Tracking.PendingWriteCursor>;
using BatchInTransaction = Torpor.Sessions.Writes.BatchInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using StatementsInTransaction = Torpor.Sessions.Writes.StatementsInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using WriteExecution = Torpor.Sessions.Writes.WriteExecution<Torpor.Sessions.Tracking.PendingWriteCursor>;

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// The guard phase of a flush (ADR-0024, Decision 3): the version-only updates of the owners are sent
/// first, verified before anything else is sent, in every execution that can receive them.
/// </summary>
public sealed class GuardPhaseExecutionTests
{
    private const uint GuardVersion = 4_000_000_000;
    private const uint RowVersion = 4_000_000_001;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AGuardFollowedByAnInsertIsTwoBatchesTheFirstHoldingTheGuardAlone(
        bool asynchronous
    )
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly, WriteKind.Insert));

        await scene.Run(BatchInTransaction.Instance, asynchronous);

        await Assert
            .That(scene.Driver.BatchSizes)
            .IsEquivalentTo([1, 1], CollectionOrdering.Matching);
        await Assert
            .That(scene.Tracker.Prepared)
            .IsEquivalentTo(["VersionOnly 0", "Insert 1"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaleGuardThrowsBeforeTheSecondBatchIsSentAndTheNextWriteWasOnlyMarked(
        bool asynchronous
    )
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly, WriteKind.Insert));

        scene.Driver.BatchAffectedFor = command =>
            command.CommandText.StartsWith("VersionOnly", StringComparison.Ordinal) ? 0 : 1;

        await Assert
            .That(async () => await scene.Run(BatchInTransaction.Instance, asynchronous))
            .Throws<StaleObjectStateException>();

        await Assert.That(scene.Driver.BatchSizes).IsEquivalentTo([1], CollectionOrdering.Matching);
        await Assert
            .That(scene.Tracker.Prepared)
            .IsEquivalentTo(["VersionOnly 0"], CollectionOrdering.Matching);
        await Assert
            .That(scene.Tracker.Marked)
            .IsEquivalentTo(["VersionOnly 0", "Insert 1"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TheGuardsOfTwoTrackersShareOneBatchAndTheRestFollows(bool asynchronous)
    {
        var parents = new GuardTracker("parents", rank: 0, WriteKind.VersionOnly, WriteKind.Insert);
        var children = new GuardTracker("children", rank: 1, WriteKind.VersionOnly);
        var scene = new Scene(parents, children);

        await scene.Run(BatchInTransaction.Instance, asynchronous);

        await Assert
            .That(scene.Driver.BatchSizes)
            .IsEquivalentTo([2, 1], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFlushWithNoGuardIsOneBatchAsBefore(bool asynchronous)
    {
        var scene = new Scene(new GuardTracker(WriteKind.Insert, WriteKind.Update));

        await scene.Run(BatchInTransaction.Instance, asynchronous);

        await Assert.That(scene.Driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AGuardAloneIsOneStatementOutsideATransactionWithNoBatch(bool asynchronous)
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly));

        await scene.Run(AutocommitStatement.Instance, asynchronous);

        await Assert.That(scene.Driver.BatchSizes).IsEmpty();
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(scene.Driver.Events).IsEqualTo("open,execute");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EachStatementIsVerifiedBeforeTheNextIsPreparedAndTheGuardComesFirst(
        bool asynchronous
    )
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly, WriteKind.Insert));

        scene.Driver.AffectedFor = command =>
            command.CommandText.StartsWith("VersionOnly", StringComparison.Ordinal) ? 0 : 1;

        await Assert
            .That(async () => await scene.Run(StatementsInTransaction.Instance, asynchronous))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(scene.Tracker.Prepared)
            .IsEquivalentTo(["VersionOnly 0"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAtomicBatchRefusesAGuardBeforeAnythingIsSent(bool asynchronous)
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly, WriteKind.Insert));

        var failure = await Assert
            .That(async () => await scene.Run(AtomicBatch.Instance, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("atomic batch");
        await Assert.That(scene.Driver.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AServerErrorOnTheBatchAfterTheGuardLeavesTheGuardVerifiedAndTheRestUnsent(
        bool asynchronous
    )
    {
        var scene = new Scene(new GuardTracker(WriteKind.VersionOnly, WriteKind.Insert));

        scene.Driver.FailsExecuteAfter = 1;

        var failure = await Assert
            .That(async () => await scene.Run(BatchInTransaction.Instance, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");
        await Assert.That(scene.Driver.BatchSizes).IsEquivalentTo([1], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EachPhaseOfAReadingBatchReadsTheVersionsItsWritesReturn(bool asynchronous)
    {
        var scene = new Scene(
            new GuardTracker(returnsVersions: true, WriteKind.VersionOnly, WriteKind.Insert)
        );

        scene.Driver.Returned.Add(GuardVersion);
        scene.Driver.Returned.Add(RowVersion);

        await scene.Run(BatchInTransaction.Instance.ReadingVersions, asynchronous);

        await Assert
            .That(scene.Tracker.Stored)
            .IsEquivalentTo([(0, GuardVersion), (1, RowVersion)], CollectionOrdering.Matching);
    }

    private sealed class Scene
    {
        private readonly Target _target;
        private readonly FlushOrder _order = new();

        public Scene(params GuardTracker[] trackers)
        {
            Driver = new ScriptedDriver { SupportsBatches = true };
            Tracker = trackers[0];

            foreach (var tracker in trackers)
            {
                _order.Place(tracker);
            }

            _target = new Target(new OwnedConnection(new ScriptedDataSource(Driver)));
        }

        public ScriptedDriver Driver { get; }

        public GuardTracker Tracker { get; }

        public async Task Run(WriteExecution execution, bool asynchronous)
        {
            var writes = new PendingWriteCursor(_order);
            var first = writes.Next();

            if (asynchronous)
            {
                await execution.ExecuteAsync(_target, writes, first, CancellationToken.None);

                return;
            }

            execution.Execute(_target, ref writes, first);
        }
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

    /// <summary>A tracker whose entry <c>i</c> needs the write <c>kinds[i]</c>, and which records what was marked and prepared.</summary>
    private sealed class GuardTracker : EntityTracker
    {
        private readonly WriteKind[] _kinds;
        private readonly bool _returnsVersions;

        public GuardTracker(params WriteKind[] kinds)
            : this("tracker", 0, kinds) { }

        public GuardTracker(bool returnsVersions, params WriteKind[] kinds)
            : this("tracker", 0, kinds) => _returnsVersions = returnsVersions;

        public GuardTracker(string name, int rank, params WriteKind[] kinds)
            : base(rank) => _kinds = kinds;

        public List<string> Marked { get; } = [];

        public List<string> Prepared { get; } = [];

        public List<(int Index, uint Version)> Stored { get; } = [];

        public override bool HasGeneratedVersion => _returnsVersions;

        public override bool ReturnsVersion(WriteKind kind) =>
            _returnsVersions && kind != WriteKind.Delete;

        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start)
        {
            for (var index = start; index < _kinds.Length; index++)
            {
                if (_kinds[index] == kind)
                {
                    Marked.Add($"{kind} {index}");

                    return new PendingWrite(this, index, kind, default);
                }
            }

            return default;
        }

        public override bool HasWrite(WriteKind kind, int start)
        {
            for (var index = start; index < _kinds.Length; index++)
            {
                if (_kinds[index] == kind)
                {
                    return true;
                }
            }

            return false;
        }

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        )
        {
            var text = $"{write.Kind} {write.Index}";

            Prepared.Add(text);

            return text;
        }

        public override void VerifyAffected(in PendingWrite write, int affected)
        {
            if (write.Kind.ChecksRows() && affected == 0)
            {
                throw new StaleObjectStateException(typeof(GuardTracker), write.Index);
            }
        }

        public override void VerifyReturnedVersion(
            in PendingWrite write,
            int affected,
            bool returned,
            uint version
        ) => Stored.Add((write.Index, version));

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
