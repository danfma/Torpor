using System;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// Which failures are the statement's (ADR-0028, Decision 4): a driver failure is logged at
/// <c>Error</c>; a cancellation at <c>Debug</c> under its own event; what Torpor raises after the
/// statement succeeded (no unique row, a hydration failure) leaves the statement logged as executed,
/// once, sync and async alike.
/// </summary>
public sealed class FailureScopeTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NoUniqueRowLogsTheStatementOnceAsExecuted(bool async)
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.Driver.ReaderFor = _ => EmptyIntColumn();

        using var session = notes.Factory.OpenSession();

        var query = session.CreateSQLQuery($"SELECT 1");

        await Assert
            .That(async () =>
            {
                _ = async ? await query.UniqueResultAsync<int>() : query.UniqueResult<int>();
            })
            .Throws<InvalidOperationException>();

        var entry = log.Entries.Single();

        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.StatementExecutedEventId);
        await Assert.That(entry.Fields["Rows"]).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AHydrationFailureLeavesTheStatementLoggedAsExecuted(bool async)
    {
        using var capture = new ActivityCapture();
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.Driver.ReaderFor = _ => NoteWithNullText();

        using var session = notes.Factory.OpenSession();

        await Assert
            .That(async () =>
            {
                _ = async ? await session.GetAsync<Note, int>(1) : session.Get<Note, int>(1);
            })
            .ThrowsException();

        var entry = log.Entries.Single();
        var statement = capture.Statements.Single();

        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.StatementExecutedEventId);
        await Assert.That(entry.Fields["Rows"]).IsEqualTo(1);
        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Unset);
    }

    [Test]
    public async Task ACancelledStatementIsLoggedAtDebugAndItsActivityIsNotAnError()
    {
        using var capture = new ActivityCapture();
        using var cancellation = new CancellationTokenSource();
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.Driver.Rows = 1;
        notes.Driver.ReaderFor = _ =>
        {
            cancellation.Cancel();

            return new ScriptedReader(notes.Driver);
        };

        using var session = notes.Factory.OpenSession();

        await Assert
            .That(async () => await session.GetAsync<Note, int>(1, cancellation.Token))
            .Throws<OperationCanceledException>();

        var entry = log.Entries.Single();
        var statement = capture.Statements.Single();

        await Assert.That(entry.Level).IsEqualTo(LogLevel.Debug);
        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.StatementCanceledEventId);
        await Assert.That(entry.EventId.Name).IsEqualTo("StatementCanceled");
        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Unset);
        await Assert
            .That(statement.GetTagItem("error.type"))
            .IsEqualTo(typeof(OperationCanceledException).FullName);
    }

    [Test]
    public async Task ACancelledBatchIsLoggedAtDebugWithItsSizeAndStatements()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            batches: true
        );

        notes.Driver.ExecuteFailure = static () => new OperationCanceledException();

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));

        await Assert
            .That(async () => await session.FlushAsync())
            .Throws<OperationCanceledException>();

        var entry = log.Entries.Single();

        await Assert.That(entry.Level).IsEqualTo(LogLevel.Debug);
        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.BatchCanceledEventId);
        await Assert.That(entry.Fields["BatchSize"]).IsEqualTo(2);
        await Assert
            .That((string)entry.Fields["Statements"]!)
            .StartsWith("[$1=?, $2=?, $3=?] INSERT");
        await Assert.That(entry.Message).DoesNotContain("[]");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADriverFailureWithASqlStateReportsItAndKeepsTheMessageOffTheSpanUnlessOptedIn(
        bool traceText
    )
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes(new SessionDiagnostics { TraceStatementText = traceText });

        notes.Driver.ReaderFor = _ =>
            throw new FakeDbException("invalid input syntax for type uuid: \"secret\"", "22P02");

        using var session = notes.Factory.OpenSession();

        await Assert.That(() => session.Get<Note, int>(1)).Throws<FakeDbException>();

        var statement = capture.Statements.Single();

        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(statement.GetTagItem("error.type")).IsEqualTo("22P02");
        await Assert.That(statement.GetTagItem("db.response.status_code")).IsEqualTo("22P02");
        await Assert
            .That(statement.StatusDescription)
            .IsEqualTo(traceText ? "invalid input syntax for type uuid: \"secret\"" : null);
    }

    private static DataTableReader EmptyIntColumn()
    {
        var table = new DataTable();

        table.Columns.Add("value", typeof(int));

        return table.CreateDataReader();
    }

    private static DataTableReader NoteWithNullText()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("text", typeof(string));
        table.Columns.Add("version", typeof(int));
        table.Rows.Add(1, DBNull.Value, 0);

        return table.CreateDataReader();
    }
}
