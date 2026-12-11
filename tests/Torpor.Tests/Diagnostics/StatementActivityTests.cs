using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// One activity per statement and per flush (ADR-0028, Decision 5), with the OpenTelemetry database
/// conventions' tags; the statement text only when opted in.
/// </summary>
public sealed class StatementActivityTests
{
    private const string InsertNote =
        "INSERT INTO \"notes\" (\"id\", \"text\", \"version\") VALUES ($1, $2, $3)";

    [Test]
    public async Task AReadIsOneClientActivityWithTheDatabaseTags()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(1);

        var statement = capture.Statements.Single();

        await Assert.That(statement.Kind).IsEqualTo(ActivityKind.Client);
        await Assert.That(statement.DisplayName).IsEqualTo("SELECT");
        await Assert.That(statement.ParentSpanId).IsEqualTo(capture.Root.SpanId);
        await Assert.That(statement.GetTagItem("db.system.name")).IsEqualTo("postgresql");
        await Assert.That(statement.GetTagItem("db.operation.name")).IsEqualTo("SELECT");
        await Assert.That(statement.GetTagItem("db.namespace")).IsEqualTo("scripted");
        await Assert.That(statement.GetTagItem("db.response.returned_rows")).IsEqualTo(1);
        await Assert.That((long)statement.GetTagItem("torpor.session.id")!).IsGreaterThan(0);
        await Assert.That(statement.GetTagItem("torpor.transaction.id")).IsNull();
        await Assert.That(statement.GetTagItem("db.query.text")).IsNull();
        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Unset);
    }

    [Test]
    public async Task TheStatementTextIsTracedOnlyWhenTheApplicationOptsIn()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes(new SessionDiagnostics { TraceStatementText = true });

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "text"));
        session.Flush();

        var statement = capture.Statements.Single();

        await Assert.That(statement.GetTagItem("db.query.text")).IsEqualTo(InsertNote);
        await Assert.That(statement.GetTagItem("torpor.rows_affected")).IsEqualTo(1);
    }

    [Test]
    public async Task AFlushIsTheParentOfItsStatements()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));
        await session.FlushAsync();

        var flush = capture.Flushes.Single();
        var statements = capture.Statements;

        await Assert.That(flush.Kind).IsEqualTo(ActivityKind.Internal);
        await Assert.That(flush.DisplayName).IsEqualTo(TorporDiagnostics.FlushActivityName);
        await Assert.That(flush.ParentSpanId).IsEqualTo(capture.Root.SpanId);
        await Assert.That(flush.GetTagItem("torpor.flush.statements")).IsEqualTo(2);
        await Assert.That(statements.Count).IsEqualTo(2);
        await Assert
            .That(statements.All(statement => statement.ParentSpanId == flush.SpanId))
            .IsTrue();
        await Assert
            .That(
                statements.All(statement =>
                    statement.GetTagItem("torpor.transaction.id") is long id && id > 0
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task ABatchIsOneActivityNamedByItsCommonOperation()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes(
            new SessionDiagnostics { TraceStatementText = true },
            batches: true
        );

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));
        session.Flush();

        var batch = capture.Statements.Single();

        await Assert.That(batch.DisplayName).IsEqualTo("BATCH INSERT");
        await Assert.That(batch.GetTagItem("db.operation.batch.size")).IsEqualTo(2);
        await Assert
            .That(batch.GetTagItem("db.query.text"))
            .IsEqualTo($"{InsertNote}; {InsertNote}");
        await Assert.That(batch.GetTagItem("torpor.rows_affected")).IsEqualTo(2);
        await Assert.That(batch.ParentSpanId).IsEqualTo(capture.Flushes.Single().SpanId);
    }

    [Test]
    public async Task AFailedStatementEndsItsActivityAndItsFlushWithAnError()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        notes.Driver.FailsExecute = true;

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));

        await Assert.That(session.Flush).Throws<InvalidOperationException>();

        var statement = capture.Statements.Single();
        var flush = capture.Flushes.Single();

        await Assert.That(statement.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert
            .That(statement.GetTagItem("error.type"))
            .IsEqualTo(typeof(InvalidOperationException).FullName);
        await Assert.That(flush.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(Activity.Current).IsSameReferenceAs(capture.Root);
    }

    [Test]
    public async Task AFlushWithNothingToWriteStartsNoActivity()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        using var session = notes.Factory.OpenSession();

        session.Flush();
        await session.FlushAsync();

        await Assert.That(capture.Stopped).IsEmpty();
    }

    [Test]
    public async Task TheCurrentActivityIsRestoredAfterEveryStatement()
    {
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(1);
        session.Add(new Note(2, "two"));
        session.Flush();

        await Assert.That(Activity.Current).IsSameReferenceAs(capture.Root);
        await Assert.That(capture.Stopped.Count).IsEqualTo(3);
    }
}
