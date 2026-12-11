using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sql.Providers;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// An observer never changes an outcome (ADR-0028, Decision 4): a logger whose <c>IsEnabled</c>
/// throws, as Microsoft's aggregate logger does when a provider throws, or an activity listener that
/// throws, leaves every statement's result, exception and session state as they would be without it.
/// </summary>
public sealed class ObserverFailureTests
{
    [Test]
    public async Task AFailedAutocommitWriteStillDiscardsTheSessionAndPropagatesTheDriversException()
    {
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = new CapturedLog { ThrowsOnIsEnabled = true } }
        );

        notes.Driver.FailsExecute = true;

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));

        var failure = await Assert.That(session.Flush).Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task AFailedAtomicBatchStillDiscardsTheSessionAndPropagatesTheDriversException()
    {
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = new CapturedLog { ThrowsOnIsEnabled = true } },
            batches: true,
            writeBatching: WriteBatching.Atomic
        );

        notes.Driver.FailsExecute = true;

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));

        var failure = await Assert
            .That(async () => await session.FlushAsync())
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task AReadAndAFlushSucceedWithALoggerWhoseIsEnabledThrows()
    {
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = new CapturedLog { ThrowsOnIsEnabled = true } }
        );

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        var note = session.Get<Note, int>(1);

        session.Add(new Note(2, "two"));
        session.Flush();
        session.Add(new Note(3, "three"));
        await session.FlushAsync();

        await Assert.That(note!.Text).IsEqualTo("text");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task ADriverExceptionWhoseSqlStateAndMessageThrowStillEndsTheActivity()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes(new SessionDiagnostics { TraceStatementText = true });

        notes.Driver.ReaderFor = _ => throw new HostileDbException();

        using var session = notes.Factory.OpenSession();

        await Assert.That(() => session.Get<Note, int>(1)).Throws<HostileDbException>();

        var statement = capture.Statements.Single();

        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert
            .That(statement.GetTagItem("error.type"))
            .IsEqualTo(typeof(HostileDbException).FullName);
        await Assert.That(Activity.Current).IsSameReferenceAs(capture.Root);
        await Assert.That(SessionObservation.OwnFailures).IsEqualTo(0);
    }

    [Test]
    public async Task AnActivityListenerThatThrowsChangesNoOutcomeAndLeavesNoActivityCurrent()
    {
        using var root = new Activity("throwing-listener-root").Start();
        var trace = root.TraceId;

        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TorporDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
                options.Parent.TraceId == trace
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None,
            ActivityStarted = activity =>
            {
                if (activity.TraceId == trace)
                {
                    throw new InvalidOperationException("Injected listener failure.");
                }
            },
            ActivityStopped = activity =>
            {
                if (activity.TraceId == trace)
                {
                    throw new InvalidOperationException("Injected listener failure.");
                }
            },
        };

        ActivitySource.AddActivityListener(listener);

        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(1);
        session.Add(new Note(2, "two"));
        session.Flush();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(Activity.Current).IsSameReferenceAs(root);
        await Assert.That(SessionObservation.OwnFailures).IsEqualTo(0);
    }

    /// <summary>A driver exception whose properties throw, as a broken driver's might.</summary>
    private sealed class HostileDbException() : System.Data.Common.DbException("hostile")
    {
        public override string SqlState => throw new InvalidOperationException("SqlState failed.");

        public override string Message => throw new InvalidOperationException("Message failed.");
    }
}
