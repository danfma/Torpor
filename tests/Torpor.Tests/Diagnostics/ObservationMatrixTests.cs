using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sql.Providers;

namespace Torpor.Tests.Diagnostics;

/// <summary>The execution sites ADR-0028, Decision 1 names, one case each.</summary>
public enum ObservedSite
{
    Read,
    ReadAsync,
    NonQuery,
    NonQueryAsync,
    ForceIncrement,
    ForceIncrementAsync,
    Autocommit,
    AutocommitAsync,
    AutocommitReturning,
    AutocommitReturningAsync,
    PerCommand,
    PerCommandAsync,
    PerCommandReturning,
    PerCommandReturningAsync,
    BatchInTransaction,
    BatchInTransactionAsync,
    BatchInTransactionReturning,
    BatchInTransactionReturningAsync,
    Atomic,
    AtomicAsync,
    AtomicReturning,
    AtomicReturningAsync,
}

/// <summary>
/// Every execution site observes its statement (ADR-0028, Decision 1): the four of
/// <c>QueryCommand</c> (a read, a native non-query, the version-only update of
/// <c>LockMode.Force</c>) and the four write executions with their sync and async flavours,
/// including the flavours that read a generated version. Each produces exactly one activity per
/// round trip, with its rows, and one log line per statement; a driver failure of each family is
/// an <c>Error</c> line and an activity in error.
/// </summary>
public sealed class ObservationMatrixTests
{
    [Test]
    [MethodDataSource(nameof(Sites))]
    public async Task EachSiteObservesItsStatementOnce(ObservedSite site)
    {
        var shape = Shape.Of(site);
        var log = new CapturedLog();

        using var capture = new ActivityCapture();

        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            batches: shape.Batches,
            writeBatching: shape.WriteBatching
        );

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        await shape.Arrange(session, notes);

        var logsBefore = log.Entries.Count;
        var statementsBefore = capture.Statements.Count;

        await shape.Act(session, notes);

        var entries = log.Entries.Skip(logsBefore).ToArray();
        var statements = capture.Statements.Skip(statementsBefore).ToArray();

        await Assert.That(statements.Length).IsEqualTo(shape.Activities);
        await Assert
            .That(statements.All(statement => statement.DisplayName == shape.DisplayName))
            .IsTrue();
        await Assert
            .That(
                statements.All(statement =>
                    Equals(statement.GetTagItem(shape.RowsTag), shape.RowsPerActivity)
                )
            )
            .IsTrue();
        await Assert.That(entries.Length).IsEqualTo(shape.LogLines);
        await Assert.That(entries.All(entry => entry.Level == LogLevel.Debug)).IsTrue();
        await Assert.That(entries.All(entry => entry.EventId.Id == shape.EventId)).IsTrue();
        await Assert.That(SessionObservation.OwnFailures).IsEqualTo(0);
    }

    [Test]
    [Arguments(ObservedSite.Read)]
    [Arguments(ObservedSite.ReadAsync)]
    [Arguments(ObservedSite.NonQuery)]
    [Arguments(ObservedSite.NonQueryAsync)]
    [Arguments(ObservedSite.Autocommit)]
    [Arguments(ObservedSite.AutocommitAsync)]
    [Arguments(ObservedSite.PerCommand)]
    [Arguments(ObservedSite.PerCommandAsync)]
    [Arguments(ObservedSite.BatchInTransaction)]
    [Arguments(ObservedSite.BatchInTransactionAsync)]
    [Arguments(ObservedSite.Atomic)]
    [Arguments(ObservedSite.AtomicAsync)]
    public async Task ADriverFailureOfEachFamilyIsAnErrorLineAndAnActivityInError(ObservedSite site)
    {
        var shape = Shape.Of(site);
        var log = new CapturedLog();

        using var capture = new ActivityCapture();

        var notes = new ObservedNotes(
            new SessionDiagnostics { LoggerFactory = log },
            batches: shape.Batches,
            writeBatching: shape.WriteBatching
        );

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        await shape.Arrange(session, notes);
        notes.Driver.FailsExecute = true;

        var failure = await Assert
            .That(async () => await shape.Act(session, notes))
            .Throws<InvalidOperationException>();

        var failed = log.Entries.Where(entry => entry.Level == LogLevel.Error).ToArray();
        var statement = capture.Statements[^1];

        await Assert.That(failure!.Message).IsEqualTo("Injected execute failure.");
        await Assert.That(failed.Length).IsEqualTo(1);
        await Assert
            .That(failed[0].EventId.Id)
            .IsEqualTo(
                shape.Batched
                    ? TorporDiagnostics.BatchFailedEventId
                    : TorporDiagnostics.StatementFailedEventId
            );
        await Assert.That(failed[0].Exception).IsSameReferenceAs(failure);
        await Assert.That(statement.Status).IsEqualTo(System.Diagnostics.ActivityStatusCode.Error);
        await Assert.That(statement.StatusDescription).IsNull();
        await Assert.That(SessionObservation.OwnFailures).IsEqualTo(0);
    }

    public static ObservedSite[] Sites() => Enum.GetValues<ObservedSite>();

    /// <summary>How one site is reached and what it must report.</summary>
    private sealed record Shape(
        Func<ISession, ObservedNotes, Task> Arrange,
        Func<ISession, ObservedNotes, Task> Act,
        bool Batches,
        WriteBatching? WriteBatching,
        int Activities,
        string DisplayName,
        string RowsTag,
        int RowsPerActivity,
        int LogLines,
        int EventId
    )
    {
        private const string Returned = "db.response.returned_rows";
        private const string Affected = "torpor.rows_affected";

        public bool Batched => Batches && Activities == 1 && LogLines == 2;

        public static Shape Of(ObservedSite site) =>
            site switch
            {
                ObservedSite.Read => Query(
                    (session, _) => Task.FromResult(session.Get<Note, int>(1)),
                    "SELECT",
                    Returned
                ),
                ObservedSite.ReadAsync => Query(
                    async (session, _) => await session.GetAsync<Note, int>(1),
                    "SELECT",
                    Returned
                ),
                ObservedSite.NonQuery => Query(
                    (session, _) =>
                        Task.FromResult(
                            session.CreateSQLQuery($"UPDATE notes SET text = 'x'").ExecuteUpdate()
                        ),
                    "UPDATE",
                    Affected
                ),
                ObservedSite.NonQueryAsync => Query(
                    async (session, _) =>
                        await session
                            .CreateSQLQuery($"UPDATE notes SET text = 'x'")
                            .ExecuteUpdateAsync(),
                    "UPDATE",
                    Affected
                ),
                ObservedSite.ForceIncrement => Increment(
                    (session, note) =>
                    {
                        session.Lock(note, LockMode.Force);

                        return Task.CompletedTask;
                    }
                ),
                ObservedSite.ForceIncrementAsync => Increment(
                    async (session, note) => await session.LockAsync(note, LockMode.Force)
                ),
                ObservedSite.Autocommit => Write(1, sync: true, returning: false, false, null),
                ObservedSite.AutocommitAsync => Write(
                    1,
                    sync: false,
                    returning: false,
                    false,
                    null
                ),
                ObservedSite.AutocommitReturning => Write(
                    1,
                    sync: true,
                    returning: true,
                    false,
                    null
                ),
                ObservedSite.AutocommitReturningAsync => Write(
                    1,
                    sync: false,
                    returning: true,
                    false,
                    null
                ),
                ObservedSite.PerCommand => Write(2, sync: true, returning: false, false, null),
                ObservedSite.PerCommandAsync => Write(
                    2,
                    sync: false,
                    returning: false,
                    false,
                    null
                ),
                ObservedSite.PerCommandReturning => Write(
                    2,
                    sync: true,
                    returning: true,
                    false,
                    null
                ),
                ObservedSite.PerCommandReturningAsync => Write(
                    2,
                    sync: false,
                    returning: true,
                    false,
                    null
                ),
                ObservedSite.BatchInTransaction => Write(
                    2,
                    sync: true,
                    returning: false,
                    true,
                    null
                ),
                ObservedSite.BatchInTransactionAsync => Write(
                    2,
                    sync: false,
                    returning: false,
                    true,
                    null
                ),
                ObservedSite.BatchInTransactionReturning => Write(
                    2,
                    sync: true,
                    returning: true,
                    true,
                    null
                ),
                ObservedSite.BatchInTransactionReturningAsync => Write(
                    2,
                    sync: false,
                    returning: true,
                    true,
                    null
                ),
                ObservedSite.Atomic => Write(
                    2,
                    sync: true,
                    returning: false,
                    true,
                    Torpor.Sql.Providers.WriteBatching.Atomic
                ),
                ObservedSite.AtomicAsync => Write(
                    2,
                    sync: false,
                    returning: false,
                    true,
                    Torpor.Sql.Providers.WriteBatching.Atomic
                ),
                ObservedSite.AtomicReturning => Write(
                    2,
                    sync: true,
                    returning: true,
                    true,
                    Torpor.Sql.Providers.WriteBatching.Atomic
                ),
                ObservedSite.AtomicReturningAsync => Write(
                    2,
                    sync: false,
                    returning: true,
                    true,
                    Torpor.Sql.Providers.WriteBatching.Atomic
                ),
                _ => throw new ArgumentOutOfRangeException(nameof(site)),
            };

        private static Shape Query(
            Func<ISession, ObservedNotes, Task> act,
            string displayName,
            string rowsTag
        ) =>
            new(
                static (_, _) => Task.CompletedTask,
                act,
                Batches: false,
                WriteBatching: null,
                Activities: 1,
                displayName,
                rowsTag,
                RowsPerActivity: 1,
                LogLines: 1,
                TorporDiagnostics.StatementExecutedEventId
            );

        private static Shape Increment(Func<ISession, Note, Task> act)
        {
            Note? note = null;
            ISessionTransaction? transaction = null;

            return new(
                (session, _) =>
                {
                    transaction = session.BeginTransaction();
                    note = session.Get<Note, int>(1);

                    return Task.CompletedTask;
                },
                async (session, _) =>
                {
                    await act(session, note!);
                    transaction!.Dispose();
                },
                Batches: false,
                WriteBatching: null,
                Activities: 1,
                "UPDATE",
                Affected,
                RowsPerActivity: 1,
                LogLines: 1,
                TorporDiagnostics.StatementExecutedEventId
            );
        }

        private static Shape Write(
            int count,
            bool sync,
            bool returning,
            bool batches,
            WriteBatching? writeBatching
        )
        {
            var batched = batches && count > 1;

            return new(
                static (_, _) => Task.CompletedTask,
                async (session, notes) =>
                {
                    // A command's returned version comes from the driver's script, not a row reader.
                    notes.Driver.ReaderFor = null;

                    for (var index = 0; index < count; index++)
                    {
                        if (returning)
                        {
                            notes.Driver.Returned.Add((uint)(10 + index));
                            session.Add(new Stamp(100 + index, "stamp"));
                        }
                        else
                        {
                            session.Add(new Note(100 + index, "note"));
                        }
                    }

                    if (sync)
                    {
                        session.Flush();
                    }
                    else
                    {
                        await session.FlushAsync();
                    }
                },
                batches,
                writeBatching,
                Activities: batched ? 1 : count,
                batched ? "BATCH INSERT" : "INSERT",
                Affected,
                RowsPerActivity: batched ? count : 1,
                LogLines: count,
                batched
                    ? TorporDiagnostics.BatchStatementExecutedEventId
                    : TorporDiagnostics.StatementExecutedEventId
            );
        }
    }
}
