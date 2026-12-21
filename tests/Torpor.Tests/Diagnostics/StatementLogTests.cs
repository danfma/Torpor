using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sql;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// The statement log (ADR-0028, Decision 4): one source-generated event per statement, its text,
/// rows, duration, session and transaction, and its parameters masked unless opted in.
/// </summary>
public sealed class StatementLogTests
{
    private const string SelectNote =
        "SELECT \"id\", \"text\", \"version\" FROM \"notes\" WHERE \"id\" = $1";

    private const string InsertNote =
        "INSERT INTO \"notes\" (\"id\", \"text\", \"version\") VALUES ($1, $2, $3)";

    [Test]
    public async Task AReadIsLoggedAtDebugWithItsTextRowsSessionAndMaskedParameters()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.ReturnsNote(424242, "secret");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(424242);

        var entry = log.Entries.Single();

        await Assert.That(entry.Category).IsEqualTo(TorporDiagnostics.StatementLogCategory);
        await Assert.That(entry.Level).IsEqualTo(LogLevel.Debug);
        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.StatementExecutedEventId);
        await Assert.That(entry.EventId.Name).IsEqualTo("StatementExecuted");
        await Assert.That(entry.Fields["Statement"]).IsEqualTo(SelectNote);
        await Assert.That(entry.Fields["Parameters"]).IsEqualTo("$1=?");
        await Assert.That(entry.Fields["Rows"]).IsEqualTo(1);
        await Assert.That((long)entry.Fields["SessionId"]!).IsGreaterThan(0);
        await Assert.That(entry.Fields["TransactionId"]).IsEqualTo(0L);
        await Assert.That((double)entry.Fields["ElapsedMilliseconds"]!).IsGreaterThanOrEqualTo(0);
        await Assert.That(entry.Message).Contains(SelectNote);
        await Assert.That(entry.Message).DoesNotContain("424242");
    }

    [Test]
    public async Task ParameterValuesAreLoggedOnlyWhenTheApplicationOptsIn()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log, LogParameterValues = true }
        );

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(3, "O'Brien"));
        session.Flush();

        var entry = log.Entries.Single();

        await Assert.That(entry.Fields["Statement"]).IsEqualTo(InsertNote);
        await Assert.That(entry.Fields["Parameters"]).IsEqualTo("$1=3, $2='O''Brien', $3=0");
        await Assert.That(entry.Fields["Rows"]).IsEqualTo(1);
    }

    [Test]
    public async Task NamedPlaceholdersNameTheMaskedParameters()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            placeholders: PlaceholderStyle.Named
        );

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(3, "text"));
        session.Flush();

        await Assert
            .That(log.Entries.Single().Fields["Parameters"])
            .IsEqualTo("@p0=?, @p1=?, @p2=?");
    }

    [Test]
    public async Task StatementsOfOneTransactionShareItsIdAndAnotherTransactionGetsAnother()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "outside"));
        session.Flush();

        using (var transaction = session.BeginTransaction())
        {
            session.Add(new Note(2, "first"));
            session.Flush();
            session.Add(new Note(3, "second"));
            session.Flush();
            transaction.Commit();
        }

        using (var transaction = session.BeginTransaction())
        {
            session.Add(new Note(4, "third"));
            session.Flush();
            transaction.Commit();
        }

        var entries = log.WithEvent(TorporDiagnostics.StatementExecutedEventId);
        var transactions = entries.Select(entry => (long)entry.Fields["TransactionId"]!).ToArray();
        var sessions = entries.Select(entry => (long)entry.Fields["SessionId"]!).Distinct();

        await Assert.That(entries.Count).IsEqualTo(4);
        await Assert.That(sessions.Count()).IsEqualTo(1);
        await Assert.That(transactions[0]).IsEqualTo(0L);
        await Assert.That(transactions[1]).IsGreaterThan(0L);
        await Assert.That(transactions[2]).IsEqualTo(transactions[1]);
        await Assert.That(transactions[3]).IsGreaterThan(0L);
        await Assert.That(transactions[3]).IsNotEqualTo(transactions[1]);
    }

    [Test]
    public async Task TwoSessionsHaveTwoIds()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.ReturnsNote(1, "text");

        using (var first = notes.Factory.OpenSession())
        {
            _ = first.Get<Note, int>(1);
        }

        using (var second = notes.Factory.OpenSession())
        {
            _ = second.Get<Note, int>(1);
        }

        var sessions = log.Entries.Select(entry => (long)entry.Fields["SessionId"]!).ToArray();

        await Assert.That(sessions[0]).IsNotEqualTo(sessions[1]);
    }

    [Test]
    public async Task EveryStatementOfABatchIsLoggedWithItsPosition()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            batches: true
        );

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));
        await session.FlushAsync();

        var entries = log.WithEvent(TorporDiagnostics.BatchStatementExecutedEventId);

        await Assert.That(log.Entries.Count).IsEqualTo(2);
        await Assert
            .That(entries.Select(entry => (int)entry.Fields["Position"]!))
            .IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        await Assert
            .That(entries.Select(entry => (int)entry.Fields["BatchSize"]!))
            .IsEquivalentTo([2, 2], CollectionOrdering.Matching);
        await Assert
            .That(entries.Select(entry => entry.Fields["Statement"]).Distinct().Single())
            .IsEqualTo(InsertNote);
        await Assert
            .That(entries.Select(entry => (int)entry.Fields["Rows"]!))
            .IsEquivalentTo([1, 1], CollectionOrdering.Matching);
        await Assert.That((long)entries[0].Fields["TransactionId"]!).IsGreaterThan(0L);
    }

    [Test]
    public async Task AFailedStatementIsLoggedAtErrorWithItsExceptionEvenWhenDebugIsOff()
    {
        var log = new CapturedLog(LogLevel.Error);
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.Driver.FailsExecute = true;

        using var session = notes.Factory.OpenSession();

        var failure = await Assert
            .That(() => session.Get<Note, int>(5))
            .Throws<InvalidOperationException>();

        var entry = log.Entries.Single();

        await Assert.That(entry.Level).IsEqualTo(LogLevel.Error);
        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.StatementFailedEventId);
        await Assert.That(entry.Exception).IsSameReferenceAs(failure);
        await Assert.That(entry.Fields["Statement"]).IsEqualTo(SelectNote);
        await Assert.That(entry.Fields["Parameters"]).IsEqualTo("$1=?");
    }

    [Test]
    public async Task AFailedBatchIsLoggedOnceWithEveryStatement()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            batches: true
        );

        notes.Driver.FailsExecute = true;

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Add(new Note(2, "two"));

        await Assert.That(session.Flush).Throws<InvalidOperationException>();

        var entry = log.Entries.Single();

        await Assert.That(entry.EventId.Id).IsEqualTo(TorporDiagnostics.BatchFailedEventId);
        await Assert.That(entry.Fields["BatchSize"]).IsEqualTo(2);
        await Assert
            .That(entry.Fields["Statements"])
            .IsEqualTo($"[$1=?, $2=?, $3=?] {InsertNote}\n[$1=?, $2=?, $3=?] {InsertNote}");
    }

    [Test]
    public async Task NothingIsLoggedForASuccessfulStatementWhenDebugIsOff()
    {
        var log = new CapturedLog(LogLevel.Information);
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(1);
        session.Add(new Note(2, "two"));
        session.Flush();

        await Assert.That(log.Entries).IsEmpty();
    }

    [Test]
    public async Task AStaleWriteIsLoggedAsExecutedWithNoRow()
    {
        var log = new CapturedLog();
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        var note = session.Get<Note, int>(1)!;

        notes.Driver.AffectedFor = _ => 0;
        note.Text = "changed";

        await Assert.That(session.Flush).Throws<StaleObjectStateException>();

        var update = log.Entries[^1];

        await Assert.That(update.EventId.Id).IsEqualTo(TorporDiagnostics.StatementExecutedEventId);
        await Assert.That((string)update.Fields["Statement"]!).StartsWith("UPDATE");
        await Assert.That(update.Fields["Rows"]).IsEqualTo(0);
    }

    [Test]
    public async Task ALoggerThatThrowsChangesNoOutcome()
    {
        var log = new CapturedLog { Throws = true };
        var notes = new ObservedNotes(new SessionDiagnostics { LoggerFactory = log });

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));
        session.Flush();
        session.Add(new Note(2, "two"));
        await session.FlushAsync();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(notes.Driver.NonQueryCalls).IsEqualTo(2);
    }

    [Test]
    public async Task AFactoryWithoutALoggerFactoryLogsNothingAndKeepsItsOptions()
    {
        var notes = new ObservedNotes();

        await Assert.That(notes.Factory.Diagnostics).IsSameReferenceAs(SessionDiagnostics.None);

        var diagnostics = new SessionDiagnostics { LogParameterValues = true };
        var observed = new ObservedNotes(diagnostics);

        await Assert.That(observed.Factory.Diagnostics).IsSameReferenceAs(diagnostics);
    }
}
