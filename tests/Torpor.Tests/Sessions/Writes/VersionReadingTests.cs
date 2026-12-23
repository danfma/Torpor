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
using Torpor.Sql;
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
/// How each execution reads the version a write returns (ADR-0016, Decision 4): the result set of
/// each returning write, the affected rows that still come from <c>RecordsAffected</c>, the order of
/// the two checks, and which failures discard the session.
/// </summary>
public sealed class VersionReadingTests
{
    private const uint FirstVersion = 4_000_000_000;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAutocommitInsertReadsItsVersionWithAReader(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert);

        scene.Driver.Returned.Add(FirstVersion);

        await scene.Run(AutocommitStatement.Instance.ReadingVersions, asynchronous);

        await Assert
            .That(scene.Tracker.Stored)
            .IsEquivalentTo([(0, FirstVersion)], CollectionOrdering.Matching);
        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(1);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(0);
        await Assert.That(scene.Discarded).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAutocommitDeleteStillUsesExecuteNonQuery(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Delete);

        await scene.Run(AutocommitStatement.Instance.ReadingVersions, asynchronous);

        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(scene.Tracker.Stored).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ThePlainExecutionNeverReadsAReturnedVersion(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert);

        await scene.Run(AutocommitStatement.Instance, asynchronous);

        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaleAutocommitUpdateThrowsBeforeTheVersionIsLookedAtAndDoesNotDiscard(
        bool asynchronous
    )
    {
        var scene = new Scene(WriteKind.Update);

        scene.Driver.Returned.Add(null);

        await Assert
            .That(async () =>
                await scene.Run(AutocommitStatement.Instance.ReadingVersions, asynchronous)
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(scene.Tracker.Stored).IsEmpty();
        await Assert.That(scene.Discarded).IsFalse();
    }

    [Test]
    [Arguments(false, 1, false)]
    [Arguments(true, 1, false)]
    [Arguments(false, 0, true)]
    [Arguments(true, 0, true)]
    public async Task AnAutocommitWriteThatReturnsNoVersionDiscardsTheSession(
        bool asynchronous,
        int fieldCount,
        bool hasRow
    )
    {
        var scene = new Scene(WriteKind.Insert);

        scene.Driver.Returned.Add(hasRow ? FirstVersion : null);
        scene.Driver.ReturnedFieldCount = fieldCount;
        scene.Driver.AffectedFor = _ => 1;

        var failure = await Assert
            .That(async () =>
                await scene.Run(AutocommitStatement.Instance.ReadingVersions, asynchronous)
            )
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("returned no generated version");
        await Assert.That(scene.Discarded).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AWriteInATransactionThatReturnsNoVersionDoesNotDiscardTheSession(
        bool asynchronous
    )
    {
        var scene = new Scene(WriteKind.Insert);

        scene.Driver.Returned.Add(null);
        scene.Driver.AffectedFor = _ => 1;

        await Assert
            .That(async () =>
                await scene.Run(StatementsInTransaction.Instance.ReadingVersions, asynchronous)
            )
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Discarded).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaleUpdateInATransactionThrowsStaleAndNotTheMissingVersion(
        bool asynchronous
    )
    {
        var scene = new Scene(WriteKind.Update);

        scene.Driver.Returned.Add(null);

        await Assert
            .That(async () =>
                await scene.Run(StatementsInTransaction.Instance.ReadingVersions, asynchronous)
            )
            .Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EachStatementOfATransactionReadsItsOwnVersion(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Update, WriteKind.Delete);

        scene.Driver.Returned.AddRange([7, 8]);

        await scene.Run(StatementsInTransaction.Instance.ReadingVersions, asynchronous);

        await Assert
            .That(scene.Tracker.Stored)
            .IsEquivalentTo([(0, 7u), (1, 8u)], CollectionOrdering.Matching);
        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(2);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ABatchMapsEachResultSetToItsWriteAndSkipsTheOthers(bool asynchronous)
    {
        var counter = new ReturningTracker(
            [WriteKind.Insert, WriteKind.Update],
            returnsVersions: false
        );

        var generated = new ReturningTracker(
            [WriteKind.Insert, WriteKind.Update, WriteKind.Delete],
            returnsVersions: true
        );

        // Commands: counter insert, generated insert, counter update, generated update, delete.
        var scene = new Scene(counter, generated);

        scene.Driver.Returned.AddRange([11, 22]);

        await scene.Run(BatchInTransaction.Instance.ReadingVersions, asynchronous);

        await Assert
            .That(generated.Stored)
            .IsEquivalentTo([(0, 11u), (1, 22u)], CollectionOrdering.Matching);
        await Assert.That(counter.Stored).IsEmpty();
        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(1);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(0);
        await Assert.That(scene.Driver.ResultSetsAdvanced).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ABatchReadsNoResultSetBeyondTheOnesItHas(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Insert);

        scene.Driver.Returned.Add(5);
        scene.Driver.AffectedFor = _ => 1;

        var failure = await Assert
            .That(async () =>
                await scene.Run(BatchInTransaction.Instance.ReadingVersions, asynchronous)
            )
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("returned no generated version");
        await Assert.That(scene.Driver.ResultSetsAdvanced).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ABatchWithNoReturningWriteUsesExecuteNonQuery(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Delete, WriteKind.Delete);

        await scene.Run(BatchInTransaction.Instance.ReadingVersions, asynchronous);

        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ThePlainBatchNeverReadsAReturnedVersion(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Update);

        await scene.Run(BatchInTransaction.Instance, asynchronous);

        await Assert.That(scene.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(scene.Driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(scene.Tracker.Stored).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaleUpdateInABatchThrowsStaleBeforeItsOwnMissingVersion(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Update, WriteKind.Update);

        scene.Driver.Returned.AddRange([null, null]);
        scene.Driver.BatchAffectedFor = _ => 0;

        await Assert
            .That(async () =>
                await scene.Run(BatchInTransaction.Instance.ReadingVersions, asynchronous)
            )
            .Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAtomicBatchOfGeneratedInsertsIsSentWithNoTransactionAndReadsEachVersion(
        bool asynchronous
    )
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Insert);

        scene.Driver.Returned.AddRange([1, 2]);

        await scene.Run(AtomicBatch.Instance.ReadingVersions, asynchronous);

        await Assert
            .That(scene.Tracker.Stored)
            .IsEquivalentTo([(0, 1u), (1, 2u)], CollectionOrdering.Matching);
        await Assert.That(scene.Driver.Events).IsEqualTo("open,execute");
        await Assert.That(scene.Discarded).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAtomicBatchThatReturnsNoVersionDiscardsTheSession(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Insert);

        scene.Driver.Returned.Add(1);

        await Assert
            .That(async () => await scene.Run(AtomicBatch.Instance.ReadingVersions, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Discarded).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAtomicBatchStillRefusesAWriteWhoseRowsAreChecked(bool asynchronous)
    {
        var scene = new Scene(WriteKind.Insert, WriteKind.Update);

        var failure = await Assert
            .That(async () => await scene.Run(AtomicBatch.Instance.ReadingVersions, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("atomic batch");
        await Assert.That(scene.Driver.Events).IsEqualTo("");
    }

    /// <summary>A flush of scripted writes over a scripted driver, and what the execution did.</summary>
    private sealed class Scene
    {
        private readonly Target _target;
        private readonly FlushOrder _order = new();

        public Scene(params WriteKind[] kinds)
            : this(new ReturningTracker(kinds, returnsVersions: true)) { }

        public Scene(params ReturningTracker[] trackers)
        {
            Driver = new ScriptedDriver { SupportsBatches = true };
            Tracker = trackers[0];

            foreach (var tracker in trackers)
            {
                _order.Place(tracker);
            }

            _target = new Target(new OwnedConnection(new ScriptedDataSource(Driver)), () =>
                Discarded = true
            );
        }

        public ScriptedDriver Driver { get; }

        public ReturningTracker Tracker { get; }

        public bool Discarded { get; private set; }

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

    private sealed class Target : IWriteTarget
    {
        public Target(SessionConnection connection, Action discard)
        {
            Connection = connection;
            ImplicitTransaction = new ImplicitTransaction(connection, discard);
            Autocommit = new AutocommitOutcome(
                connection,
                SqlStateFailureClassifier.Instance,
                discard
            );
        }

        public SessionConnection Connection { get; }

        public IParameterBinder Binder { get; } = new NoopBinder();

        public ImplicitTransaction ImplicitTransaction { get; }

        public AutocommitOutcome Autocommit { get; }

        public void BeforeSend() { }
    }

    /// <summary>
    /// A tracker of a generated-version entity whose writes are scripted by kind, one entry per
    /// write. Its checks are the real ones: updates and deletes check their rows, inserts and updates
    /// return a version, and a missing one is an <see cref="InvalidOperationException"/>.
    /// </summary>
    private sealed class ReturningTracker(WriteKind[] kinds, bool returnsVersions)
        : EntityTracker(0)
    {
        public List<(int Index, uint Version)> Stored { get; } = [];

        public override bool HasGeneratedVersion => returnsVersions;

        public override bool ReturnsVersion(WriteKind kind) =>
            returnsVersions && kind != WriteKind.Delete;

        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start)
        {
            for (var index = start; index < kinds.Length; index++)
            {
                if (kinds[index] == kind)
                {
                    return new PendingWrite(this, index, kind, default);
                }
            }

            return default;
        }

        public override bool HasWrite(WriteKind kind, int start) => NextWrite(kind, start).Exists;

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => $"WRITE {write.Index}";

        public override void VerifyAffected(in PendingWrite write, int affected)
        {
            if (write.Kind.ChecksRows() && affected == 0)
            {
                throw new StaleObjectStateException(typeof(ReturningTracker), write.Index);
            }
        }

        public override void VerifyReturnedVersion(
            in PendingWrite write,
            int affected,
            bool returned,
            uint version
        )
        {
            if (!returned)
            {
                throw new InvalidOperationException(
                    "The write returned no generated version (affected rows: " + affected + ")."
                );
            }

            Stored.Add((write.Index, version));
        }

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
