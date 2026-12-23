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
using AtomicBatch = Torpor.Sessions.Writes.AtomicBatch<Torpor.Sessions.Tracking.PendingWriteCursor>;
using AutocommitStatement = Torpor.Sessions.Writes.AutocommitStatement<Torpor.Sessions.Tracking.PendingWriteCursor>;
using BatchInTransaction = Torpor.Sessions.Writes.BatchInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using StatementsInTransaction = Torpor.Sessions.Writes.StatementsInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using WriteExecution = Torpor.Sessions.Writes.WriteExecution<Torpor.Sessions.Tracking.PendingWriteCursor>;

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// The signal every execution gives its target right before it hands a command or a batch to the
/// driver (ADR-0033, Decision 4): after the write is bound, before the driver is reached, once per
/// command or batch. A target that settles a failure by whether anything was sent relies on it.
/// </summary>
public sealed class BeforeSendSignalTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAutocommitStatementSignalsAfterBindingAndBeforeTheDriver(bool asynchronous)
    {
        var scene = new Scene(writes: 1);

        await scene.Run(AutocommitStatement.Instance, asynchronous);

        await Assert.That(scene.Order).IsEqualTo("bind 0,signal,driver");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnAtomicBatchSignalsOnceAfterBindingEveryWriteAndBeforeTheDriver(
        bool asynchronous
    )
    {
        var scene = new Scene(writes: 2);

        await scene.Run(AtomicBatch.Instance, asynchronous);

        await Assert.That(scene.Order).IsEqualTo("bind 0,bind 1,signal,driver");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StatementsInATransactionSignalOncePerCommandBeforeItsDriverCall(
        bool asynchronous
    )
    {
        var scene = new Scene(writes: 2);

        await scene.Run(StatementsInTransaction.Instance, asynchronous);

        await Assert.That(scene.Order).IsEqualTo("bind 0,signal,driver,bind 1,signal,driver");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ABatchInATransactionSignalsOnceAfterBindingEveryWriteAndBeforeTheDriver(
        bool asynchronous
    )
    {
        var scene = new Scene(writes: 2);

        await scene.Run(BatchInTransaction.Instance, asynchronous);

        await Assert.That(scene.Order).IsEqualTo("bind 0,bind 1,signal,driver");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AWriteThatFailsToBindIsNeverSignalled(bool asynchronous)
    {
        var scene = new Scene(writes: 2) { FailsBindingAt = 1 };

        await Assert
            .That(async () => await scene.Run(BatchInTransaction.Instance, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Order).IsEqualTo("bind 0");
    }

    /// <summary>Inserts over a scripted driver; every step that matters is appended to one timeline.</summary>
    private sealed class Scene
    {
        private readonly Target _target;
        private readonly FlushOrder _order = new();

        public Scene(int writes)
        {
            var driver = new ScriptedDriver { SupportsBatches = true };

            driver.OnExecute = () => Timeline.Add("driver");

            _order.Place(new InsertingTracker(writes, this));
            _target = new Target(new OwnedConnection(new ScriptedDataSource(driver)), () =>
                Timeline.Add("signal")
            );
        }

        public List<string> Timeline { get; } = [];

        /// <summary>Gets the timeline as one line, for an assertion that keeps its order.</summary>
        public string Order => string.Join(",", Timeline);

        public int FailsBindingAt { get; init; } = -1;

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
        private readonly Action _signal;

        public Target(SessionConnection connection, Action signal)
        {
            _signal = signal;
            Connection = connection;
            ImplicitTransaction = new ImplicitTransaction(connection, static () => { });
            Autocommit = new AutocommitOutcome(
                connection,
                SqlStateFailureClassifier.Instance,
                static () => { }
            );
        }

        public SessionConnection Connection { get; }

        public IParameterBinder Binder { get; } = new NoopBinder();

        public ImplicitTransaction ImplicitTransaction { get; }

        public AutocommitOutcome Autocommit { get; }

        public void BeforeSend() => _signal();
    }

    /// <summary>A tracker with <c>count</c> new entries, whose binding is a line of the scene's timeline.</summary>
    private sealed class InsertingTracker(int count, Scene scene) : EntityTracker(0)
    {
        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start) =>
            kind == WriteKind.Insert && start < count
                ? new PendingWrite(this, start, kind, default)
                : default;

        public override bool HasWrite(WriteKind kind, int start) => NextWrite(kind, start).Exists;

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        )
        {
            if (write.Index == scene.FailsBindingAt)
            {
                throw new InvalidOperationException("Injected binding failure.");
            }

            scene.Timeline.Add($"bind {write.Index}");

            return "WRITE";
        }

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
