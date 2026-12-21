using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using System.Threading;

namespace Torpor.Diagnostics;

/// <summary>
/// What one session's connection records while it is observed (ADR-0028, Decision 1): its ids, the
/// statement running now and the flush running now. Created at the first statement or flush that is
/// observed, so a session that never is pays nothing. A session runs one statement at a time, so one
/// slot holds the running statement; one that begins while another is still recorded ends the old
/// one first.
/// </summary>
/// <remarks>
/// Every public member is total: an observer never changes a statement's outcome (ADR-0028,
/// Decision 4). What reaches code Torpor does not own (a logger, an activity listener, an
/// instrument's listener, the driver's parameters and counts) is guarded where it is called and
/// ignored when it throws. Each member also has a last catch for Torpor's own code, which counts the
/// bug (<see cref="OwnFailures"/>) and writes it to the debug output, never failing the statement.
/// </remarks>
internal sealed class SessionObservation
{
    private static long _lastSession;
    private static long _lastTransaction;
    private static int _ownFailures;

    private const string ParametersUnavailable = "<parameters unavailable>";

    private readonly StatementObserver _observer;

    private long _transactionId;

    // The running statement.
    private bool _running;
    private int _countedFlushStatements;
    private bool _logs;
    private long _started;
    private Activity? _activity;
    private DbCommand? _command;
    private DbBatch? _batch;
    private int _rows;

    // The running flush.
    private bool _flushing;
    private Activity? _flushActivity;
    private int _flushStatements;

    public SessionObservation(StatementObserver observer)
    {
        _observer = observer;
        SessionId = Interlocked.Increment(ref _lastSession);
    }

    /// <summary>Gets the session's id in the log and on activities: a process-wide sequence number.</summary>
    public long SessionId { get; }

    /// <summary>Gets whether a flush is being observed.</summary>
    public bool Flushing => _flushing;

    /// <summary>Forgets the transaction id: the transaction ended, or another began.</summary>
    public void TransactionChanged() => _transactionId = 0;

    /// <summary>Records a row a read returned.</summary>
    public void RowRead()
    {
        if (_running)
        {
            _rows++;
        }
    }

    /// <summary>Begins observing a command right before the driver runs it.</summary>
    /// <param name="command">The command, opened and enlisted.</param>
    /// <param name="inTransaction">Whether it runs in a transaction.</param>
    public void Begin(DbCommand command, bool inTransaction)
    {
        try
        {
            var started = Start();

            if (_flushing)
            {
                _flushStatements++;
                _countedFlushStatements = 1;
                _command = command;
                _batch = null;
            }
            else if (started)
            {
                _command = command;
            }

            if (!started)
            {
                return;
            }

            _activity = StartStatementActivity(command, batch: null, inTransaction);
            _started = Stopwatch.GetTimestamp();
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>Begins observing a batch right before the driver runs it.</summary>
    /// <param name="batch">The batch, opened and enlisted.</param>
    /// <param name="inTransaction">Whether it runs in a transaction.</param>
    public void Begin(DbBatch batch, bool inTransaction)
    {
        try
        {
            var started = Start();

            if (_flushing)
            {
                var batchSize = BatchSize(batch);

                _flushStatements += batchSize;
                _countedFlushStatements = batchSize;
                _batch = batch;
                _command = null;
            }
            else if (started)
            {
                _batch = batch;
            }

            if (!started)
            {
                return;
            }

            _activity = StartStatementActivity(command: null, batch, inTransaction);
            _started = Stopwatch.GetTimestamp();
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>Ends the running read as executed: the rows it read.</summary>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndRead(bool inTransaction)
    {
        try
        {
            if (_command is null)
            {
                return;
            }

            if (!_running)
            {
                _command = null;
                _countedFlushStatements = 0;

                return;
            }

            End(_rows, read: true, inTransaction);
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>
    /// Cancels an observed statement rejected locally before anything was sent (for example, an
    /// unsupported column-array parameter that falls back to a batch): reverses any flush statement
    /// count (even when only flush metrics listen) and stops any open activity without logging a
    /// failure or marking error status. Note that an active <see cref="Activity"/> listener still
    /// observes the stopped span with <see cref="ActivityStatusCode.Unset"/>, followed by the
    /// fallback execution's own statement activity.
    /// </summary>
    public void Cancel()
    {
        try
        {
            if (_flushing && _countedFlushStatements > 0)
            {
                _flushStatements = Math.Max(0, _flushStatements - _countedFlushStatements);
            }

            _countedFlushStatements = 0;

            if (!_running)
            {
                _command = null;
                _batch = null;

                return;
            }

            var activity = _activity;

            Clear();
            Stop(activity);
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>Ends the running command as executed: the rows it affected.</summary>
    /// <param name="affected">The rows the driver reported.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndAffected(int affected, bool inTransaction)
    {
        try
        {
            if (_command is null)
            {
                return;
            }

            if (!_running)
            {
                _command = null;
                _countedFlushStatements = 0;

                return;
            }

            End(affected, read: false, inTransaction);
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>Ends the running batch as executed: each statement's affected rows, read before it is disposed.</summary>
    /// <param name="batch">The batch; only the running one is ended.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndBatch(DbBatch batch, bool inTransaction)
    {
        try
        {
            if (batch is null || !ReferenceEquals(_batch, batch))
            {
                return;
            }

            if (!_running)
            {
                _batch = null;
                _countedFlushStatements = 0;

                return;
            }

            var elapsed = Elapsed();
            var logs = _logs;
            var activity = _activity;

            Clear();

            var total = 0;
            var count = BatchSize(batch);

            for (var index = 0; index < count; index++)
            {
                var command = CommandAt(batch, index);
                var affected = RecordsAffected(command);

                total += Math.Max(affected, 0);

                if (logs && command is not null)
                {
                    LogBatchStatement(command, index + 1, count, elapsed, affected, inTransaction);
                }
            }

            if (activity is not null)
            {
                activity.SetTag("torpor.rows_affected", total);
                Stop(activity);
            }
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>
    /// Ends the running statement as failed by the driver and logs the failure, even when the
    /// statement was not observed (the failure path only): the command comes with the call. A
    /// cancellation is logged at <c>Debug</c>, not as a failure.
    /// </summary>
    /// <param name="command">The command that failed.</param>
    /// <param name="failure">What the driver threw.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void Fail(DbCommand command, Exception failure, bool inTransaction)
    {
        try
        {
            var activity = _running ? _activity : null;

            Clear();
            Failed(activity, failure);

            var canceled = failure is OperationCanceledException;

            if (canceled ? !_observer.LogsStatements : !_observer.LogsFailures)
            {
                return;
            }

            var transaction = TransactionId(inTransaction);
            var parameters = ParametersOf(command);
            var text = TextOf(command);

            if (canceled)
            {
                Quietly(() =>
                    StatementLog.StatementCanceled(
                        _observer.Logger!,
                        failure,
                        SessionId,
                        transaction,
                        parameters,
                        text
                    )
                );

                return;
            }

            Quietly(() =>
                StatementLog.StatementFailed(
                    _observer.Logger!,
                    failure,
                    SessionId,
                    transaction,
                    parameters,
                    text
                )
            );
        }
        catch (Exception bug)
        {
            Bug(bug);
        }
    }

    /// <summary>Ends the running batch as failed and logs the failure; see <see cref="Fail(DbCommand, Exception, bool)"/>.</summary>
    /// <param name="batch">The batch that failed.</param>
    /// <param name="failure">What the driver threw.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void Fail(DbBatch batch, Exception failure, bool inTransaction)
    {
        try
        {
            var activity = _running ? _activity : null;

            Clear();
            Failed(activity, failure);

            var canceled = failure is OperationCanceledException;

            if (canceled ? !_observer.LogsStatements : !_observer.LogsFailures)
            {
                return;
            }

            var transaction = TransactionId(inTransaction);
            var statements = Statements(batch);
            var count = BatchSize(batch);

            if (canceled)
            {
                Quietly(() =>
                    StatementLog.BatchCanceled(
                        _observer.Logger!,
                        failure,
                        count,
                        SessionId,
                        transaction,
                        statements
                    )
                );

                return;
            }

            Quietly(() =>
                StatementLog.BatchFailed(
                    _observer.Logger!,
                    failure,
                    count,
                    SessionId,
                    transaction,
                    statements
                )
            );
        }
        catch (Exception bug)
        {
            Bug(bug);
        }
    }

    /// <summary>Begins observing a flush that has a statement to send, when something listens.</summary>
    public void BeginFlush()
    {
        try
        {
            if (_flushing)
            {
                // A flush that missed its end: stop its activity, record nothing for it.
                var abandoned = _flushActivity;

                ClearFlush();
                Stop(abandoned);
            }

            if (!TorporTelemetry.ObservesFlushes)
            {
                return;
            }

            _flushing = true;
            _flushStatements = 0;
            _flushActivity = StartFlushActivity();
        }
        catch (Exception failure)
        {
            Bug(failure);
        }
    }

    /// <summary>
    /// Ends the observed flush. A flush that sent a statement records each flush instrument once; one
    /// that sent none records nothing, and its activity ends in error when it failed.
    /// </summary>
    /// <param name="trackedEntities">The entities the session tracks now.</param>
    /// <param name="failure">What the flush threw, or <see langword="null"/>.</param>
    public void EndFlush(int trackedEntities, Exception? failure)
    {
        try
        {
            if (!_flushing)
            {
                return;
            }

            var activity = _flushActivity;
            var statements = _flushStatements;

            ClearFlush();

            if (statements > 0)
            {
                Record(TorporTelemetry.FlushStatements, statements);
                Record(TorporTelemetry.FlushTrackedEntities, trackedEntities);
            }

            if (activity is null)
            {
                return;
            }

            activity.SetTag("torpor.flush.statements", statements);

            if (failure is not null)
            {
                Failed(activity, failure);

                return;
            }

            Stop(activity);
        }
        catch (Exception bug)
        {
            Bug(bug);
        }
    }

    /// <summary>Starts the running statement's record; ends one still recorded first.</summary>
    /// <returns>Whether the statement is observed.</returns>
    private bool Start()
    {
        if (_running)
        {
            // A site that missed its end: never leave an activity running.
            var abandoned = _activity;

            Clear();
            Stop(abandoned);
        }

        var logs = _observer.LogsStatements;

        if (!logs && !TorporTelemetry.Source.HasListeners())
        {
            return false;
        }

        _running = true;
        _logs = logs;
        _rows = 0;

        return true;
    }

    /// <summary>
    /// Starts a statement's activity, with the tags a sampler may read passed at creation (ADR-0028,
    /// Decision 5). Builds nothing without a listener of the source.
    /// </summary>
    private Activity? StartStatementActivity(DbCommand? command, DbBatch? batch, bool inTransaction)
    {
        var source = TorporTelemetry.Source;

        if (!source.HasListeners())
        {
            return null;
        }

        var operation = command is not null
            ? SqlOperation.Of(TextOf(command))
            : OperationOf(batch!);
        var database = command is not null ? DatabaseOf(command) : DatabaseOf(batch!);
        var tags = new List<KeyValuePair<string, object?>>(4)
        {
            new("db.system.name", _observer.SystemName),
        };

        if (operation is not null)
        {
            tags.Add(new("db.operation.name", operation));
        }

        if (!string.IsNullOrEmpty(database))
        {
            tags.Add(new("db.namespace", database));
        }

        if (_observer.Diagnostics.TraceStatementText)
        {
            tags.Add(
                new("db.query.text", command is not null ? TextOf(command) : JoinedText(batch!))
            );
        }

        var activity = StartActivity(
            source,
            TorporDiagnostics.StatementActivityName,
            ActivityKind.Client,
            tags
        );

        if (activity is not { IsAllDataRequested: true })
        {
            return activity;
        }

        activity.DisplayName = operation ?? _observer.SystemName;
        activity.SetTag("torpor.session.id", SessionId);

        if (inTransaction)
        {
            activity.SetTag("torpor.transaction.id", TransactionId(inTransaction));
        }

        if (batch is not null && BatchSize(batch) is var size and >= 2)
        {
            activity.SetTag("db.operation.batch.size", size);
        }

        return activity;
    }

    private Activity? StartFlushActivity()
    {
        var source = TorporTelemetry.Source;

        if (!source.HasListeners())
        {
            return null;
        }

        var activity = StartActivity(
            source,
            TorporDiagnostics.FlushActivityName,
            ActivityKind.Internal,
            tags: null
        );

        activity?.SetTag("torpor.session.id", SessionId);

        return activity;
    }

    private void End(int rows, bool read, bool inTransaction)
    {
        var elapsed = Elapsed();
        var logs = _logs;
        var activity = _activity;
        var command = _command!;

        Clear();

        if (logs)
        {
            LogStatement(command, elapsed, rows, inTransaction);
        }

        if (activity is not null)
        {
            activity.SetTag(read ? "db.response.returned_rows" : "torpor.rows_affected", rows);
            Stop(activity);
        }
    }

    private void LogStatement(DbCommand command, double elapsed, int rows, bool inTransaction)
    {
        if (!_observer.LogsStatements)
        {
            return;
        }

        // Computed before the call: the generated method checks the level again, so only the call is guarded.
        var transaction = TransactionId(inTransaction);
        var parameters = ParametersOf(command);
        var text = TextOf(command);

        Quietly(() =>
            StatementLog.StatementExecuted(
                _observer.Logger!,
                elapsed,
                rows,
                SessionId,
                transaction,
                parameters,
                text
            )
        );
    }

    private void LogBatchStatement(
        DbBatchCommand command,
        int position,
        int batchSize,
        double elapsed,
        int affected,
        bool inTransaction
    )
    {
        if (!_observer.LogsStatements)
        {
            return;
        }

        // Computed before the call, as in LogStatement.
        var transaction = TransactionId(inTransaction);
        var parameters = ParametersOf(command);
        var text = TextOf(command);

        Quietly(() =>
            StatementLog.BatchStatementExecuted(
                _observer.Logger!,
                position,
                batchSize,
                elapsed,
                affected,
                SessionId,
                transaction,
                parameters,
                text
            )
        );
    }

    private double Elapsed() => Stopwatch.GetElapsedTime(_started).TotalMilliseconds;

    private long TransactionId(bool inTransaction)
    {
        if (!inTransaction)
        {
            return 0;
        }

        if (_transactionId == 0)
        {
            _transactionId = Interlocked.Increment(ref _lastTransaction);
        }

        return _transactionId;
    }

    private void Clear()
    {
        _running = false;
        _countedFlushStatements = 0;
        _logs = false;
        _activity = null;
        _command = null;
        _batch = null;
        _rows = 0;
    }

    private void ClearFlush()
    {
        _flushing = false;
        _countedFlushStatements = 0;
        _flushActivity = null;
        _flushStatements = 0;

        if (!_running)
        {
            _command = null;
            _batch = null;
        }
    }

    /// <summary>
    /// Ends an activity whose statement or flush failed (ADR-0028, Decision 5). A cancellation
    /// leaves the status unset; any other failure is an error. A <see cref="DbException"/> with a
    /// SQLSTATE reports it as <c>error.type</c> and <c>db.response.status_code</c>. The status
    /// description carries the exception's message only with <c>TraceStatementText</c>: a database
    /// message can quote a value (ADR-0028, "Masking").
    /// </summary>
    private void Failed(Activity? activity, Exception failure)
    {
        if (activity is null)
        {
            return;
        }

        try
        {
            var state = SqlStateOf(failure);

            if (state is not null)
            {
                activity.SetTag("db.response.status_code", state);
                activity.SetTag("error.type", state);
            }
            else
            {
                activity.SetTag("error.type", failure.GetType().FullName);
            }

            if (failure is not OperationCanceledException)
            {
                activity.SetStatus(
                    ActivityStatusCode.Error,
                    _observer.Diagnostics.TraceStatementText ? MessageOf(failure) : null
                );
            }
        }
        finally
        {
            Stop(activity);
        }
    }

    private string Statements(DbBatch batch)
    {
        var text = new StringBuilder();
        var count = BatchSize(batch);

        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                text.Append('\n');
            }

            var command = CommandAt(batch, index);

            text.Append('[')
                .Append(command is null ? "" : ParametersOf(command))
                .Append("] ")
                .Append(command is null ? "" : TextOf(command));
        }

        return text.ToString();
    }

    // What follows reads the driver's objects or calls a listener: guarded, because a failure there
    // is not Torpor's bug and must not change the statement's outcome.

    private string ParametersOf(DbCommand command)
    {
        try
        {
            return ParameterText.Of(
                command.Parameters,
                _observer.Placeholders,
                _observer.Diagnostics.LogParameterValues
            );
        }
        catch (Exception)
        {
            return ParametersUnavailable;
        }
    }

    private string ParametersOf(DbBatchCommand command)
    {
        try
        {
            return ParameterText.Of(
                command.Parameters,
                _observer.Placeholders,
                _observer.Diagnostics.LogParameterValues
            );
        }
        catch (Exception)
        {
            return ParametersUnavailable;
        }
    }

    private static string? SqlStateOf(Exception failure)
    {
        try
        {
            return failure is DbException { SqlState: { Length: > 0 } state } ? state : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? MessageOf(Exception failure)
    {
        try
        {
            return failure.Message;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string TextOf(DbCommand command)
    {
        try
        {
            return command.CommandText;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string TextOf(DbBatchCommand command)
    {
        try
        {
            return command.CommandText;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string? DatabaseOf(DbCommand command)
    {
        try
        {
            return command.Connection?.Database;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? DatabaseOf(DbBatch batch)
    {
        try
        {
            return batch.Connection?.Database;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int BatchSize(DbBatch batch)
    {
        try
        {
            return batch.BatchCommands.Count;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static DbBatchCommand? CommandAt(DbBatch batch, int index)
    {
        try
        {
            return batch.BatchCommands[index];
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int RecordsAffected(DbBatchCommand? command)
    {
        try
        {
            return command?.RecordsAffected ?? -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static string? OperationOf(DbBatch batch)
    {
        try
        {
            return SqlOperation.OfBatch(batch);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string JoinedText(DbBatch batch)
    {
        var text = new StringBuilder();
        var count = BatchSize(batch);

        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                text.Append("; ");
            }

            var command = CommandAt(batch, index);

            text.Append(command is null ? "" : TextOf(command));
        }

        return text.ToString();
    }

    /// <summary>
    /// Starts an activity. A listener that throws from its sampler or its start callback leaves no
    /// activity of Torpor's running: one that became current is stopped again.
    /// </summary>
    private static Activity? StartActivity(
        ActivitySource source,
        string name,
        ActivityKind kind,
        IEnumerable<KeyValuePair<string, object?>>? tags
    )
    {
        var previous = Activity.Current;

        try
        {
            return source.StartActivity(name, kind, default(ActivityContext), tags);
        }
        catch (Exception)
        {
            if (Activity.Current is { } leaked && leaked != previous && leaked.Source == source)
            {
                Stop(leaked);
            }

            return null;
        }
    }

    private static void Stop(Activity? activity)
    {
        if (activity is null)
        {
            return;
        }

        try
        {
            activity.Stop();
        }
        catch (Exception)
        {
            // A listener's stop callback threw before the activity restored the current one: restore
            // it here, so no stopped activity of Torpor's stays current.
            if (Activity.Current == activity)
            {
                Activity.Current = activity.Parent;
            }
        }
    }

    private static void Record(Histogram<int> histogram, int value)
    {
        if (!histogram.Enabled)
        {
            return;
        }

        try
        {
            histogram.Record(value);
        }
        catch (Exception)
        {
            // A meter listener threw.
        }
    }

    private static void Quietly(Action log)
    {
        try
        {
            log();
        }
        catch (Exception)
        {
            // A logger threw (Microsoft's aggregate logger rethrows its providers' failures).
        }
    }

    /// <summary>
    /// Gets the failures of Torpor's own observation code swallowed since the process started: a
    /// bug, never a logger's or a listener's failure. The tests assert it stays 0.
    /// </summary>
    public static int OwnFailures => Volatile.Read(ref _ownFailures);

    /// <summary>
    /// Reports a bug in Torpor's own observation code without failing the statement: counted for the
    /// tests and written to the debug output (<see cref="Debug.Fail(string)"/> would end a process
    /// without a debugger).
    /// </summary>
    private static void Bug(Exception failure)
    {
        Interlocked.Increment(ref _ownFailures);
        Debug.WriteLine($"Statement observation failed in Torpor's own code: {failure}");
    }
}
