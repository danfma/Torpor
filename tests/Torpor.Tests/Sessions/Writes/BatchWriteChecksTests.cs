using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// The writes of a batch whose outcome is looked at (ADR-0010, Decision 3) are kept in an array
/// rented from the shared pool (benchmark note 0014): a batch with more of them than the first
/// array holds must still verify every one, in batch order, each against its own command.
/// </summary>
public sealed class BatchWriteChecksTests
{
    private const int Writes = 40;
    private const int StaleWrite = 33;

    [Test]
    public async Task EveryCheckedWriteIsVerifiedInOrderAgainstItsOwnCommandAfterTheArrayGrew()
    {
        var driver = new ScriptedDriver
        {
            BatchAffectedFor = command => command.CommandText == $"write {StaleWrite}" ? 0 : 1,
        };

        using var connection = new ScriptedDataSource(driver).CreateConnection();
        using var batch = connection.CreateBatch();

        var tracker = new RecordingTracker();
        var checks = default(BatchWriteChecks);

        for (var index = 0; index < Writes; index++)
        {
            var command = batch.CreateBatchCommand();
            var write = new PendingWrite(tracker, index, WriteKind.Update, default);

            command.CommandText = $"write {index}";
            checks.Note(batch.BatchCommands.Count, write, readsVersions: false);
            batch.BatchCommands.Add(command);
        }

        checks.CaptureAffected(batch);
        checks.Verify();

        await Assert.That(checks.HasAffectedRowChecks).IsTrue();

        checks.Release();

        await Assert.That(tracker.Verified.Count).IsEqualTo(Writes);

        for (var index = 0; index < Writes; index++)
        {
            await Assert
                .That(tracker.Verified[index])
                .IsEqualTo((index, index == StaleWrite ? 0 : 1));
        }
    }

    [Test]
    public async Task AWriteThatNeedsNoCheckIsNotKeptAndReleasingNothingIsHarmless()
    {
        var tracker = new RecordingTracker { ChecksEveryWrite = false };
        var checks = default(BatchWriteChecks);

        checks.Note(
            0,
            new PendingWrite(tracker, 0, WriteKind.Insert, default),
            readsVersions: false
        );

        checks.Verify();
        checks.Release();
        checks.Release();

        await Assert.That(checks.HasAffectedRowChecks).IsFalse();
        await Assert.That(tracker.Verified.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ReleasingTwiceDoesNothingAndLeavesTheStructAsEmptyAsADefaultOne()
    {
        var tracker = new RecordingTracker();
        var checks = default(BatchWriteChecks);

        checks.Note(
            0,
            new PendingWrite(tracker, 0, WriteKind.Update, default),
            readsVersions: false
        );

        await Assert.That(checks.HasAffectedRowChecks).IsTrue();

        checks.Release();
        checks.Release();

        await Assert.That(checks.HasAffectedRowChecks).IsFalse();
        await Assert.That(checks.ReadsVersions).IsFalse();

        checks.Verify();

        await Assert.That(tracker.Verified.Count).IsEqualTo(0);
    }

    /// <summary>A tracker whose updates are checked, and which records what it was asked to verify.</summary>
    private sealed class RecordingTracker() : EntityTracker(0)
    {
        public bool ChecksEveryWrite { get; init; } = true;

        public List<(int Index, int Affected)> Verified { get; } = [];

        public override bool ChecksRows(WriteKind kind) => ChecksEveryWrite;

        public override void VerifyAffected(in PendingWrite write, int affected) =>
            Verified.Add((write.Index, affected));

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
