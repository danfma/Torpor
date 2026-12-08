using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Flushing;

namespace Torpor.Tests.Sessions.Flushing;

/// <summary>
/// The table of ADR-0006, Decision 9: which <see cref="QueryExecution"/> each mode picks per
/// statement kind and transaction, what each execution asks of the session, and whether a commit
/// flushes first.
/// </summary>
public sealed class FlushPolicyTests
{
    [Test]
    [Arguments(FlushMode.Auto, nameof(StatementKind.Query), true, nameof(FlushThenExecute))]
    [Arguments(FlushMode.Auto, nameof(StatementKind.Stream), true, nameof(FlushThenExecute))]
    [Arguments(FlushMode.Auto, nameof(StatementKind.Command), true, nameof(FlushThenExecute))]
    [Arguments(FlushMode.Auto, nameof(StatementKind.Query), false, nameof(FlushWithStatement))]
    [Arguments(
        FlushMode.Auto,
        nameof(StatementKind.Stream),
        false,
        nameof(RejectPendingThenExecute)
    )]
    [Arguments(FlushMode.Auto, nameof(StatementKind.Command), false, nameof(FlushWithStatement))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Query), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Stream), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Command), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Query), false, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Stream), false, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Commit, nameof(StatementKind.Command), false, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Query), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Stream), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Command), true, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Query), false, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Stream), false, nameof(ExecuteOnly))]
    [Arguments(FlushMode.Manual, nameof(StatementKind.Command), false, nameof(ExecuteOnly))]
    public async Task EachModePicksTheExecutionOfTheTable(
        FlushMode mode,
        string kind,
        bool inTransaction,
        string expected
    )
    {
        var policy = FlushPolicy.For(mode);
        var statement = Enum.Parse<StatementKind>(kind);

        await Assert.That(policy.Mode).IsEqualTo(mode);
        await Assert
            .That(policy.ExecutionFor(statement, inTransaction).GetType().Name)
            .IsEqualTo(expected);
    }

    [Test]
    public async Task AnUndefinedModeHasNoPolicy() =>
        await Assert
            .That(() => FlushPolicy.For((FlushMode)3))
            .Throws<ArgumentOutOfRangeException>();

    [Test]
    [Arguments(FlushMode.Auto, false, "flush")]
    [Arguments(FlushMode.Commit, false, "flush")]
    [Arguments(FlushMode.Manual, false, "")]
    [Arguments(FlushMode.Auto, true, "flush-async")]
    [Arguments(FlushMode.Commit, true, "flush-async")]
    [Arguments(FlushMode.Manual, true, "")]
    public async Task ACommitFlushesFirstUnlessTheModeIsManual(
        FlushMode mode,
        bool asynchronous,
        string expected
    )
    {
        var target = new RecordingFlushTarget();
        var policy = FlushPolicy.For(mode);

        if (asynchronous)
        {
            await policy.BeforeCommitAsync(target, CancellationToken.None);
        }
        else
        {
            policy.BeforeCommit(target);
        }

        await Assert.That(target.Calls).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExecuteOnlyAsksNothingOfTheSession(bool asynchronous)
    {
        var target = new RecordingFlushTarget();

        var scoped = await Before(ExecuteOnly.Instance, target, asynchronous);

        await Assert.That(scoped).IsFalse();
        await Assert.That(target.Calls).IsEqualTo("");
    }

    [Test]
    [Arguments(false, "flush")]
    [Arguments(true, "flush-async")]
    public async Task FlushThenExecuteFlushesAndBeginsNothing(bool asynchronous, string expected)
    {
        var target = new RecordingFlushTarget();

        var scoped = await Before(FlushThenExecute.Instance, target, asynchronous);

        await Assert.That(scoped).IsFalse();
        await Assert.That(target.Calls).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false, false, "flush-into-implicit")]
    [Arguments(false, true, "flush-into-implicit")]
    [Arguments(true, false, "flush-into-implicit-async")]
    [Arguments(true, true, "flush-into-implicit-async")]
    public async Task FlushWithStatementIsScopedOnlyWhenItBeganTheImplicitTransaction(
        bool asynchronous,
        bool pending,
        string expected
    )
    {
        var target = new RecordingFlushTarget { Pending = pending };

        var scoped = await Before(FlushWithStatement.Instance, target, asynchronous);

        await Assert.That(scoped).IsEqualTo(pending);
        await Assert.That(target.Calls).IsEqualTo(expected);
    }

    [Test]
    public async Task FlushWithStatementCommitsAfterTheStatementAndRollsBackOnFailure()
    {
        var target = new RecordingFlushTarget();
        var execution = FlushWithStatement.Instance;

        execution.AfterStatement(target);
        await execution.AfterStatementAsync(target, CancellationToken.None);
        execution.StatementFailed(target);
        await execution.StatementFailedAsync(target);

        await Assert
            .That(target.Calls)
            .IsEqualTo(
                "commit-implicit,commit-implicit-async,rollback-implicit,rollback-implicit-async"
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RejectPendingThenExecuteRefusesPendingChangesBeforeAnyIo(bool asynchronous)
    {
        var target = new RecordingFlushTarget { Pending = true };

        await Assert
            .That(async () => await Before(RejectPendingThenExecute.Instance, target, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "The session has pending changes and no transaction: call Flush() or open a transaction before streaming."
            );

        await Assert.That(target.Calls).IsEqualTo("verify-stream-ownership,has-pending");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RejectPendingThenExecuteStreamsWithoutPendingChanges(bool asynchronous)
    {
        var target = new RecordingFlushTarget();

        var scoped = await Before(RejectPendingThenExecute.Instance, target, asynchronous);

        await Assert.That(scoped).IsFalse();
        await Assert.That(target.Calls).IsEqualTo("verify-stream-ownership,has-pending");
    }

    private static async ValueTask<bool> Before(
        QueryExecution execution,
        IFlushTarget target,
        bool asynchronous
    ) =>
        asynchronous
            ? await execution.BeforeStatementAsync(target, CancellationToken.None)
            : execution.BeforeStatement(target);
}
