using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Flushing;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The entity statement that owns a call's staging set (ADR-0006, Decision 9), run through
/// <see cref="QueryRun"/>: it publishes the set after the implicit commit, drops it when the call
/// fails, leaves it unpublished when the commit fails, and a nested open fails without dropping the
/// outer set.
/// </summary>
public sealed class StagedRowsTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASuccessfulCallPublishesOnlyAfterTheImplicitCommit(bool asynchronous)
    {
        var tracker = NewTracker();
        var trackedAtCommit = true;
        var log = new RecordingFlushTarget
        {
            Pending = true,
            OnCommit = () => trackedAtCommit = tracker.TryFind("a", ReadMode.NoPromotion, out _),
        };

        var widgets = await Run(
            new ScriptedDriver { Rows = 1 },
            log,
            tracker,
            asynchronous,
            ("a", "first")
        );

        await Assert.That(trackedAtCommit).IsFalse();
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widgets[0]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedCommitPublishesNothing(bool asynchronous)
    {
        var tracker = NewTracker();
        var log = new RecordingFlushTarget { Pending = true, FailsCommit = true };

        await Assert
            .That(async () =>
                await Run(
                    new ScriptedDriver { Rows = 1 },
                    log,
                    tracker,
                    asynchronous,
                    ("a", "first")
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected commit failure.");

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedRowDropsTheSetSoTheNextCallCanOpenOne(bool asynchronous)
    {
        var tracker = NewTracker();
        var log = new RecordingFlushTarget();

        await Assert
            .That(async () =>
                await Run(
                    new ScriptedDriver { Rows = 2 },
                    log,
                    tracker,
                    asynchronous,
                    ("a", "first"),
                    ("b", null)
                )
            )
            .Throws<InvalidCastException>();

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsFalse();

        tracker.Add(new Widget("a", "no reservation left"));

        var widgets = await Run(
            new ScriptedDriver { Rows = 1 },
            log,
            tracker,
            asynchronous,
            ("b", "second")
        );

        await Assert.That(tracker.TryFind("b", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widgets[0]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADriverFailureWhileReadingDropsTheSet(bool asynchronous)
    {
        var tracker = NewTracker();
        var driver = new ScriptedDriver { Rows = 2, FailsReadAt = 1 };

        await Assert
            .That(async () =>
                await Run(
                    driver,
                    new RecordingFlushTarget(),
                    tracker,
                    asynchronous,
                    ("a", "first"),
                    ("b", "second")
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsFalse();

        tracker.OpenStaging();
        tracker.DropStaged();
    }

    /// <summary>
    /// A nested call of the same entity type, while the outer call's set is open: it throws from its
    /// own open, before any driver call, disposes its command, and leaves the outer set as it was.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ANestedCallThrowsAlreadyOpenAndKeepsTheOuterSet(bool asynchronous)
    {
        var tracker = NewTracker();
        var driver = new ScriptedDriver { Rows = 1 };

        tracker.OpenStaging();

        var outer = tracker.MaterializeStaged(
            new OneRowReader(["name", "id"], ["outer", "a"]),
            Map(1, 0),
            EntityRefresh.None,
            default,
            out _
        );

        await Assert
            .That(async () =>
                await Run(
                    driver,
                    new RecordingFlushTarget(),
                    tracker,
                    asynchronous,
                    ("b", "nested")
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already open");

        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);

        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(outer);
        await Assert.That(tracker.TryFind("b", ReadMode.NoPromotion, out _)).IsFalse();
    }

    /// <summary>
    /// The same nested call inside a transaction its flush began: the refused open rolls that
    /// transaction back like any failed statement, and the outer set is kept.
    /// </summary>
    [Test]
    [Arguments(false, "flush-into-implicit,rollback-implicit")]
    [Arguments(true, "flush-into-implicit-async,rollback-implicit-async")]
    public async Task ANestedCallInItsImplicitTransactionRollsItBack(
        bool asynchronous,
        string expected
    )
    {
        var tracker = NewTracker();
        var log = new RecordingFlushTarget { Pending = true };

        tracker.OpenStaging();
        StagedRow(tracker, "a", "outer");

        await Assert
            .That(async () =>
                await Run(
                    new ScriptedDriver { Rows = 1 },
                    log,
                    tracker,
                    asynchronous,
                    ("b", "nested")
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already open");

        await Assert.That(log.Calls).IsEqualTo(expected);

        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsTrue();
    }

    /// <summary>
    /// A flush that completes asynchronously before the statement: the rows are staged after it and
    /// published after the commit.
    /// </summary>
    [Test]
    public async Task AFlushThatYieldsBeforeTheRowsStillStagesAndPublishesAfterTheCommit()
    {
        var tracker = NewTracker();
        var log = new RecordingFlushTarget { Pending = true, YieldsFlush = true };

        var widgets = await Run(
            new ScriptedDriver { Rows = 1 },
            log,
            tracker,
            true,
            ("a", "first")
        );

        await Assert.That(log.Calls).IsEqualTo("flush-into-implicit-async,commit-implicit-async");
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widgets[0]);
    }

    /// <summary>
    /// A flush that fails after yielding: the statement never runs, so no set is opened and the
    /// command is disposed.
    /// </summary>
    [Test]
    public async Task AFlushThatFailsAfterYieldingOpensNoSetAndDisposesTheCommand()
    {
        var tracker = NewTracker();
        var driver = new ScriptedDriver { Rows = 1 };
        var log = new RecordingFlushTarget
        {
            Pending = true,
            YieldsFlush = true,
            FailsFlush = true,
        };

        await Assert
            .That(async () => await Run(driver, log, tracker, true, ("a", "first")))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected flush failure.");

        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("");

        tracker.OpenStaging();
        tracker.DropStaged();
    }

    private static async ValueTask<IList<Widget>> Run(
        ScriptedDriver driver,
        RecordingFlushTarget log,
        EntityTracker<Widget> tracker,
        bool asynchronous,
        params (string Id, string? Name)[] rows
    )
    {
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var origin = new TestOrigin(connection, log, FlushWithStatement.Instance);
        var statement = new StagedRows<IList<Widget>, WidgetRows>(
            new WidgetRows(tracker, rows),
            CommandBehavior.Default
        );

        return asynchronous
            ? await QueryRun.RunAsync<IList<Widget>, StagedRows<IList<Widget>, WidgetRows>>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Query,
                CancellationToken.None
            )
            : QueryRun.Run<IList<Widget>, StagedRows<IList<Widget>, WidgetRows>>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Query
            );
    }
}
