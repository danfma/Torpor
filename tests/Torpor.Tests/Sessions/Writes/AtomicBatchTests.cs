using System;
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

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// The invariant of <see cref="AtomicBatch"/> (ADR-0010, Decision 3): a write whose affected rows
/// are checked never reaches it, because 0 rows in a batch outside a transaction cannot be undone.
/// The session never sends one, so only a direct call can show the guard.
/// </summary>
public sealed class AtomicBatchTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACheckedWriteIsRefusedBeforeAnythingIsSent(bool asynchronous)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var target = new Target(connection);
        var tracker = new CheckedTracker();
        var first = new PendingWrite(tracker, 0, WriteKind.Update, default);

        var failure = await Assert
            .That(async () => await Run(target, tracker, first, asynchronous))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("atomic batch");
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnUncheckedWriteIsSentInOneBatch(bool asynchronous)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var target = new Target(connection);
        var tracker = new CheckedTracker();
        var first = new PendingWrite(tracker, 0, WriteKind.Insert, default);

        await Run(target, tracker, first, asynchronous);

        await Assert.That(driver.Events).IsEqualTo("open,execute");
    }

    private static async Task Run(
        Target target,
        EntityTracker tracker,
        PendingWrite first,
        bool asynchronous
    )
    {
        var order = new FlushOrder();

        order.Place(tracker);

        var writes = new PendingWriteCursor(order);

        if (asynchronous)
        {
            await AtomicBatch.Instance.ExecuteAsync(target, writes, first, CancellationToken.None);

            return;
        }

        AtomicBatch.Instance.Execute(target, ref writes, first);
    }

    private sealed class Target(SessionConnection connection) : IWriteTarget
    {
        public SessionConnection Connection => connection;

        public IParameterBinder Binder { get; } = new NoopBinder();

        public ImplicitTransaction ImplicitTransaction => throw new NotSupportedException();

        public AutocommitOutcome Autocommit { get; } =
            new(connection, SqlStateFailureClassifier.Instance, () => { });

        public void BeforeSend() { }
    }

    /// <summary>A tracker with no pending write of its own, whose updates and deletes are checked.</summary>
    private sealed class CheckedTracker() : EntityTracker(0)
    {
        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start) => default;

        public override bool HasWrite(WriteKind kind, int start) => false;

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => "WRITE";

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
