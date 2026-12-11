using System;
using System.Data.Common;
using System.Diagnostics;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Torpor.Diagnostics;

/// <summary>
/// What one session's connection records while it is observed (ADR-0028, Decision 1): its ids, the
/// statement running now and the flush running now. Created at the first statement or flush that is
/// observed, so a session that never is pays nothing. A session runs one statement at a time, so one
/// slot holds the running statement; one that begins while another is still recorded ends the old
/// one first.
/// </summary>
/// <remarks>
/// Every member that reaches a logger, a listener or an instrument swallows what they throw: an
/// observer never changes a statement's outcome (ADR-0028, Decision 4).
/// </remarks>
internal sealed class SessionObservation
{
    private static long _lastSession;
    private static long _lastTransaction;

    private readonly StatementObserver _observer;

    private long _transactionId;

    // The running statement.
    private bool _running;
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
        if (_flushing)
        {
            _flushStatements++;
        }

        if (!Start(inTransaction))
        {
            return;
        }

        _command = command;

        if (_activity is { IsAllDataRequested: true } activity)
        {
            Describe(
                activity,
                SqlOperation.Of(command.CommandText),
                command.Connection?.Database,
                command.CommandText,
                batchSize: 0
            );
        }
    }

    /// <summary>Begins observing a batch right before the driver runs it.</summary>
    /// <param name="batch">The batch, opened and enlisted.</param>
    /// <param name="inTransaction">Whether it runs in a transaction.</param>
    public void Begin(DbBatch batch, bool inTransaction)
    {
        if (_flushing)
        {
            _flushStatements += batch.BatchCommands.Count;
        }

        if (!Start(inTransaction))
        {
            return;
        }

        _batch = batch;

        if (_activity is { IsAllDataRequested: true } activity)
        {
            Describe(
                activity,
                SqlOperation.OfBatch(batch),
                batch.Connection?.Database,
                _observer.Diagnostics.TraceStatementText ? JoinedText(batch) : null,
                batch.BatchCommands.Count
            );
        }
    }

    /// <summary>Ends the running read: the rows it read.</summary>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndRead(bool inTransaction)
    {
        if (_running)
        {
            End(_rows, read: true, inTransaction);
        }
    }

    /// <summary>Ends the running command: the rows it affected.</summary>
    /// <param name="affected">The rows the driver reported.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndAffected(int affected, bool inTransaction)
    {
        if (_running)
        {
            End(affected, read: false, inTransaction);
        }
    }

    /// <summary>Ends the running batch: each statement's affected rows, read before it is disposed.</summary>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void EndBatch(bool inTransaction)
    {
        if (!_running || _batch is not { } batch)
        {
            return;
        }

        var elapsed = Elapsed();
        var logs = _logs;
        var activity = _activity;

        Clear();

        try
        {
            var commands = batch.BatchCommands;
            var total = 0;

            for (var index = 0; index < commands.Count; index++)
            {
                var command = commands[index];
                var affected = command.RecordsAffected;

                total += Math.Max(affected, 0);

                if (logs && _observer.Logger is { } logger)
                {
                    LogBatchStatement(
                        logger,
                        command,
                        index + 1,
                        commands.Count,
                        elapsed,
                        affected,
                        inTransaction
                    );
                }
            }

            if (activity is not null)
            {
                activity.SetTag("torpor.rows_affected", total);
                activity.Stop();
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            StopQuietly(activity);
        }
    }

    private void LogBatchStatement(
        ILogger logger,
        DbBatchCommand command,
        int position,
        int batchSize,
        double elapsed,
        int affected,
        bool inTransaction
    )
    {
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        // Computed before the call: the generated method checks the level again, so only the call is guarded.
        var transaction = TransactionId(inTransaction);
        var parameters = ParametersOf(command.Parameters);

        StatementLog.BatchStatementExecuted(
            logger,
            position,
            batchSize,
            elapsed,
            affected,
            SessionId,
            transaction,
            parameters,
            command.CommandText
        );
    }

    /// <summary>
    /// Ends the running statement as failed and logs the failure, even when the statement was not
    /// observed (the failure path only): the command comes with the call.
    /// </summary>
    /// <param name="command">The command that failed.</param>
    /// <param name="failure">What it threw.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void Fail(DbCommand command, Exception failure, bool inTransaction)
    {
        var activity = _running ? _activity : null;

        Clear();

        try
        {
            Failed(activity, failure);

            if (_observer.LogsFailures)
            {
                StatementLog.StatementFailed(
                    _observer.Logger!,
                    failure,
                    SessionId,
                    TransactionId(inTransaction),
                    ParametersOf(command.Parameters),
                    command.CommandText
                );
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            StopQuietly(activity);
        }
    }

    /// <summary>Ends the running batch as failed and logs the failure; see <see cref="Fail(DbCommand, Exception, bool)"/>.</summary>
    /// <param name="batch">The batch that failed.</param>
    /// <param name="failure">What it threw.</param>
    /// <param name="inTransaction">Whether it ran in a transaction.</param>
    public void Fail(DbBatch batch, Exception failure, bool inTransaction)
    {
        var activity = _running ? _activity : null;

        Clear();

        try
        {
            Failed(activity, failure);

            if (_observer.LogsFailures)
            {
                StatementLog.BatchFailed(
                    _observer.Logger!,
                    failure,
                    batch.BatchCommands.Count,
                    SessionId,
                    TransactionId(inTransaction),
                    Statements(batch)
                );
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            StopQuietly(activity);
        }
    }

    /// <summary>Begins observing a flush that has a statement to send, when something listens.</summary>
    public void BeginFlush()
    {
        EndFlush(trackedEntities: 0, failure: null);

        if (!TorporTelemetry.ObservesFlushes)
        {
            return;
        }

        _flushing = true;
        _flushStatements = 0;

        try
        {
            _flushActivity = TorporTelemetry.Source.StartActivity(
                TorporDiagnostics.FlushActivityName,
                ActivityKind.Internal
            );

            _flushActivity?.SetTag("torpor.session.id", SessionId);
        }
        catch (Exception)
        {
            // See the remarks on the type.
            _flushActivity = null;
        }
    }

    /// <summary>Ends the observed flush: its activity, and one recording of each flush instrument.</summary>
    /// <param name="trackedEntities">The entities the session tracks now.</param>
    /// <param name="failure">What the flush threw, or <see langword="null"/>.</param>
    public void EndFlush(int trackedEntities, Exception? failure)
    {
        if (!_flushing)
        {
            return;
        }

        var activity = _flushActivity;
        var statements = _flushStatements;

        _flushing = false;
        _flushActivity = null;
        _flushStatements = 0;

        try
        {
            if (TorporTelemetry.FlushStatements.Enabled)
            {
                TorporTelemetry.FlushStatements.Record(statements);
            }

            if (TorporTelemetry.FlushTrackedEntities.Enabled)
            {
                TorporTelemetry.FlushTrackedEntities.Record(trackedEntities);
            }

            if (activity is not null)
            {
                activity.SetTag("torpor.flush.statements", statements);

                if (failure is not null)
                {
                    Failed(activity, failure);

                    return;
                }

                activity.Stop();
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            StopQuietly(activity);
        }
    }

    /// <summary>Starts the running statement's record; ends one still recorded first.</summary>
    /// <returns>Whether the statement is observed.</returns>
    private bool Start(bool inTransaction)
    {
        if (_running)
        {
            // A site that missed its end: never leave an activity running.
            var abandoned = _activity;

            Clear();
            StopQuietly(abandoned);
        }

        if (!_observer.ObservesStatements)
        {
            return false;
        }

        _running = true;
        _logs = _observer.LogsStatements;
        _rows = 0;

        try
        {
            _activity = TorporTelemetry.Source.StartActivity(
                TorporDiagnostics.StatementActivityName,
                ActivityKind.Client
            );

            if (_activity is { IsAllDataRequested: true } activity)
            {
                activity.SetTag("torpor.session.id", SessionId);

                if (inTransaction)
                {
                    activity.SetTag("torpor.transaction.id", TransactionId(inTransaction));
                }
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            _activity = null;
        }

        _started = Stopwatch.GetTimestamp();

        return true;
    }

    private void Describe(
        Activity activity,
        string? operation,
        string? database,
        string? text,
        int batchSize
    )
    {
        try
        {
            activity.DisplayName = operation
                ?? _observer.SystemName
                ?? TorporDiagnostics.StatementActivityName;

            if (_observer.SystemName is { } system)
            {
                activity.SetTag("db.system.name", system);
            }

            if (operation is not null)
            {
                activity.SetTag("db.operation.name", operation);
            }

            if (batchSize >= 2)
            {
                activity.SetTag("db.operation.batch.size", batchSize);
            }

            if (!string.IsNullOrEmpty(database))
            {
                activity.SetTag("db.namespace", database);
            }

            if (text is not null && _observer.Diagnostics.TraceStatementText)
            {
                activity.SetTag("db.query.text", text);
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
        }
    }

    private void End(int rows, bool read, bool inTransaction)
    {
        var elapsed = Elapsed();
        var logs = _logs;
        var activity = _activity;
        var command = _command;

        Clear();

        try
        {
            if (logs && command is not null && _observer.Logger is { } logger)
            {
                LogStatement(logger, command, elapsed, rows, inTransaction);
            }

            if (activity is not null)
            {
                activity.SetTag(read ? "db.response.returned_rows" : "torpor.rows_affected", rows);
                activity.Stop();
            }
        }
        catch (Exception)
        {
            // See the remarks on the type.
            StopQuietly(activity);
        }
    }

    private void LogStatement(
        ILogger logger,
        DbCommand command,
        double elapsed,
        int rows,
        bool inTransaction
    )
    {
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        // Computed before the call, as in LogBatchStatement.
        var transaction = TransactionId(inTransaction);
        var parameters = ParametersOf(command.Parameters);

        StatementLog.StatementExecuted(
            logger,
            elapsed,
            rows,
            SessionId,
            transaction,
            parameters,
            command.CommandText
        );
    }

    private string ParametersOf(DbParameterCollection parameters) =>
        ParameterText.Of(
            parameters,
            _observer.Placeholders,
            _observer.Diagnostics.LogParameterValues
        );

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
        _logs = false;
        _activity = null;
        _command = null;
        _batch = null;
        _rows = 0;
    }

    private static void Failed(Activity? activity, Exception failure)
    {
        if (activity is null)
        {
            return;
        }

        try
        {
            activity.SetTag("error.type", failure.GetType().FullName);
            activity.SetStatus(ActivityStatusCode.Error, failure.Message);
        }
        finally
        {
            activity.Stop();
        }
    }

    private static void StopQuietly(Activity? activity)
    {
        try
        {
            activity?.Stop();
        }
        catch (Exception)
        {
            // See the remarks on the type.
        }
    }

    private static string JoinedText(DbBatch batch)
    {
        var text = new StringBuilder();
        var commands = batch.BatchCommands;

        for (var index = 0; index < commands.Count; index++)
        {
            if (index > 0)
            {
                text.Append("; ");
            }

            text.Append(commands[index].CommandText);
        }

        return text.ToString();
    }

    private string Statements(DbBatch batch)
    {
        var text = new StringBuilder();
        var commands = batch.BatchCommands;

        for (var index = 0; index < commands.Count; index++)
        {
            if (index > 0)
            {
                text.Append('\n');
            }

            var command = commands[index];

            text.Append('[')
                .Append(ParametersOf(command.Parameters))
                .Append("] ")
                .Append(command.CommandText);
        }

        return text.ToString();
    }
}
