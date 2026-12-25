using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// The script behind the scripted ADO.NET classes: what each driver call does, and a log of the
/// calls that reached it. Failures are <see cref="InvalidOperationException"/>s naming the call, so
/// a test can tell which one propagated.
/// </summary>
internal sealed class ScriptedDriver
{
    private readonly List<string> _events = [];
    private int _connectionsCreated;
    private int _executions;

    /// <summary>Gets the driver calls, in order: open, begin, execute, read, close.</summary>
    public string Events => string.Join(",", _events);

    /// <summary>
    /// Gets or sets whether the calls are logged in <see cref="Events"/>; the allocation probe turns
    /// it off, so that the log's growth is not counted as the flush's.
    /// </summary>
    public bool RecordsEvents { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the readers' asynchronous read and dispose complete
    /// before they return instead of yielding first. An allocation probe needs it: a per-thread
    /// count of an asynchronous call is only exact when the whole call runs on the measuring thread.
    /// </summary>
    public bool AnswersAtOnce { get; set; }

    /// <summary>Gets the number of connection objects created, opened or not.</summary>
    public int ConnectionsCreated => Volatile.Read(ref _connectionsCreated);

    /// <summary>Gets the number of commands disposed.</summary>
    public int CommandsDisposed { get; private set; }

    /// <summary>Gets or sets a value indicating whether connections report <c>CanCreateBatch</c>.</summary>
    public bool SupportsBatches { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the connections open and begin without looking at the
    /// token they are given, as a driver that does not honour cancellation does, so that a test can
    /// tell whether the code under test stopped before calling it.
    /// </summary>
    public bool IgnoresCancellation { get; set; }

    /// <summary>Gets or sets a value indicating whether the next open throws.</summary>
    public bool FailsOpen { get; set; }

    /// <summary>Gets or sets what the next open throws instead of opening, when set.</summary>
    public Exception? OpenFailure { get; set; }

    /// <summary>Gets or sets a value indicating whether every execution throws.</summary>
    public bool FailsExecute { get; set; }

    /// <summary>Gets or sets what every execution throws instead of the injected failure, when set.</summary>
    public Func<Exception>? ExecuteFailure { get; set; }

    /// <summary>Gets or sets the number of executions that succeed before every later one throws; -1 for none.</summary>
    public int FailsExecuteAfter { get; set; } = -1;

    /// <summary>Gets the number of commands each executed batch held, in the order they ran.</summary>
    public List<int> BatchSizes { get; } = [];

    /// <summary>Gets or sets the number of rows a reader returns.</summary>
    public int Rows { get; set; }

    public object? Scalar { get; set; }

    public Func<DbCommand, DbDataReader>? ReaderFor { get; set; }

    public Func<DbCommand, int>? AffectedFor { get; set; }

    /// <summary>
    /// The versions the writes of a returning flush return, one result set per returning command, in
    /// order; <see langword="null"/> is a set with no row. A single command takes the first; a batch
    /// takes them all.
    /// </summary>
    public List<uint?> Returned { get; } = [];

    /// <summary>Gets or sets the field count a returning reader reports.</summary>
    public int ReturnedFieldCount { get; set; } = 1;

    /// <summary>Gets the number of commands and batches executed with <c>ExecuteNonQuery</c>.</summary>
    public int NonQueryCalls { get; private set; }

    /// <summary>Gets the number of commands and batches executed with <c>ExecuteReader</c>.</summary>
    public int ReaderCalls { get; private set; }

    /// <summary>Gets the number of times a returning reader moved to the next result set.</summary>
    public int ResultSetsAdvanced { get; set; }

    public void CountNonQuery() => NonQueryCalls++;

    public void CountReader() => ReaderCalls++;

    /// <summary>Gets or sets what receives the text of each command of a batch as the batch executes, in order.</summary>
    public Action<string>? OnBatchStatement { get; set; }

    public Func<DbBatchCommand, int>? BatchAffectedFor { get; set; }

    /// <summary>
    /// Gets or sets what creates the parameter collection of each command and batch command; by
    /// default one that stores nothing. The statement log tests read the parameters back.
    /// </summary>
    public Func<DbParameterCollection>? CreateParameters { get; set; }

    /// <summary>Gets or sets what creates a command's parameter; by default it cannot.</summary>
    public Func<DbParameter>? CreateParameter { get; set; }

    public int Commits { get; private set; }

    public int Rollbacks { get; private set; }

    /// <summary>Gets or sets a value indicating whether a commit throws, after it counts.</summary>
    public bool FailsCommit { get; set; }

    /// <summary>Gets or sets a value indicating whether a rollback throws, after it counts.</summary>
    public bool FailsRollback { get; set; }

    public void Commit()
    {
        Commits++;

        if (FailsCommit)
        {
            throw Failure("commit");
        }
    }

    public void Rollback()
    {
        Rollbacks++;

        if (FailsRollback)
        {
            throw Failure("rollback");
        }
    }

    public Action? BeforeCommandCreation { get; set; }

    /// <summary>Gets or sets what runs when a command or batch reaches the driver's execution, before it can fail.</summary>
    public Action? OnExecute { get; set; }

    /// <summary>Gets or sets the zero-based read call that throws; -1 for none.</summary>
    public int FailsReadAt { get; set; } = -1;

    /// <summary>Gets or sets a value indicating whether closing a reader throws.</summary>
    public bool FailsClose { get; set; }

    /// <summary>Gets or sets a value indicating whether disposing a command throws, after it counts as disposed.</summary>
    public bool FailsCommandDispose { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether an opened connection reports itself broken, as after
    /// a network failure.
    /// </summary>
    public bool Broken { get; set; }

    public void ConnectionCreated() => Interlocked.Increment(ref _connectionsCreated);

    public void CommandDisposed()
    {
        CommandsDisposed++;

        if (FailsCommandDispose)
        {
            throw Failure("command dispose");
        }
    }

    public void Open()
    {
        if (FailsOpen)
        {
            FailsOpen = false;

            throw Failure("open");
        }

        if (OpenFailure is { } failure)
        {
            OpenFailure = null;

            throw failure;
        }

        Log("open");
    }

    public void Begin() => Log("begin");

    public void Execute(bool inTransaction)
    {
        OnExecute?.Invoke();

        if (ExecuteFailure is { } failure)
        {
            throw failure();
        }

        if (FailsExecute || (FailsExecuteAfter >= 0 && _executions >= FailsExecuteAfter))
        {
            throw Failure("execute");
        }

        _executions++;

        Log(inTransaction ? "execute-in-transaction" : "execute");
    }

    public void Read(int call)
    {
        if (call == FailsReadAt)
        {
            throw Failure("read");
        }

        Log("read");
    }

    public void Close()
    {
        if (FailsClose)
        {
            throw Failure("close");
        }

        Log("close");
    }

    private void Log(string call)
    {
        if (RecordsEvents)
        {
            _events.Add(call);
        }
    }

    private static InvalidOperationException Failure(string call) =>
        new($"Injected {call} failure.");
}
