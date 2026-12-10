using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// The in-memory database behind the fake ADO.NET classes: it records every executed command and
/// every connection and transaction event, keeps the commands that survived (committed, or run
/// outside a transaction), and answers queries from a script of results. When it supports batches,
/// a batch outside a transaction is all-or-nothing, as PostgreSQL runs one through Npgsql.
/// </summary>
internal sealed class FakeDatabase(bool supportsBatches = false)
{
    private readonly Queue<RowReader> _results = new();
    private readonly List<ExecutedCommand> _commands = [];
    private readonly List<ExecutedCommand> _persisted = [];
    private readonly List<ExecutedCommand> _uncommitted = [];
    private readonly List<string> _events = [];
    private readonly Queue<int> _affectedRows = new();
    private readonly Queue<uint?> _returnedVersions = new();

    private int _commandsBeforeFailure = -1;
    private Exception? _failure;
    private bool _failureBreaksConnection;
    private bool _failsOpen;
    private bool _cancelsOpen;
    private bool _failsCommit;
    private bool _failsRollback;
    private bool _failsTransactionDispose;
    private bool _failsStatementDispose;
    private bool _failsEnlist;
    private CancellationTokenSource? _cancelsOnOpen;

    /// <summary>Gets every executed command, in order, including those a rollback undid.</summary>
    public IReadOnlyList<ExecutedCommand> Commands => _commands;

    /// <summary>Gets the commands whose effect survived: committed, or run outside a transaction.</summary>
    public IReadOnlyList<ExecutedCommand> Persisted => _persisted;

    /// <summary>Gets the connection and transaction events, in order: open, begin, commit, rollback, broken, close.</summary>
    public string Events => string.Join(",", _events);

    /// <summary>Gets the number of batches executed, each one round trip.</summary>
    public int Batches { get; private set; }

    /// <summary>Gets a value indicating whether connections report <c>CanCreateBatch</c>.</summary>
    public bool SupportsBatches => supportsBatches;

    /// <summary>Gets a value indicating whether an injected failure broke the connection.</summary>
    public bool ConnectionBroken { get; private set; }

    /// <summary>
    /// Gets the number of commands and batches disposed, including those that threw.
    /// </summary>
    public int StatementsDisposed { get; private set; }

    /// <summary>Gets the number of connection objects created, opened or not.</summary>
    public int ConnectionsCreated { get; private set; }

    /// <summary>Scripts the next query to return one row.</summary>
    public void ReturnsRow(IReadOnlyList<(string Name, object? Value)> columns) =>
        _results.Enqueue(new RowReader(columns));

    /// <summary>Scripts the next query to return one row whose reader fails where told.</summary>
    public void ReturnsRow(
        IReadOnlyList<(string Name, object? Value)> columns,
        ReaderFailure failure
    ) => _results.Enqueue(new RowReader(columns, failure: failure));

    /// <summary>
    /// Scripts the next query to return several rows of the same columns: the first row's names
    /// and values, then the values of each next row.
    /// </summary>
    /// <param name="first">The first row's columns.</param>
    /// <param name="next">The values of the rows after it, in column order.</param>
    /// <param name="failsAtRow">The row (counting from 1) whose read throws; 0 for none.</param>
    /// <param name="cancelsAfterFirstRow">A source cancelled once the first row was read.</param>
    public void ReturnsRows(
        IReadOnlyList<(string Name, object? Value)> first,
        IReadOnlyList<object?[]> next,
        int failsAtRow = 0,
        CancellationTokenSource? cancelsAfterFirstRow = null
    ) =>
        _results.Enqueue(
            new RowReader(
                first,
                nextRows: next,
                failsAtRow: failsAtRow,
                cancelsAfterFirstRow: cancelsAfterFirstRow
            )
        );

    /// <summary>
    /// Scripts the versions the next returning writes (<c>RETURNING "xmin"</c>) return, one per
    /// command in execution order, whether it runs alone or in a batch; <see langword="null"/> is a
    /// result set with no row. A returning command with none scripted gets no result set at all.
    /// </summary>
    /// <param name="versions">The returned versions.</param>
    public void ReturnsVersions(params uint?[] versions)
    {
        foreach (var version in versions)
        {
            _returnedVersions.Enqueue(version);
        }
    }

    /// <summary>Forgets the versions no command took, and restores the field count to one.</summary>
    public void ResetReturnedVersions()
    {
        _returnedVersions.Clear();
        ReturnedFieldCount = 1;
        ReturnedColumnIsText = false;
        ReturnedValueIsNull = false;
    }

    /// <summary>Gets or sets the field count a returning write's reader reports; 1 unless a test says otherwise.</summary>
    public int ReturnedFieldCount { get; set; } = 1;

    /// <summary>Gets or sets whether a returning write's column is text instead of the <c>uint</c> version.</summary>
    public bool ReturnedColumnIsText { get; set; }

    /// <summary>Gets or sets whether the value of a returning write's row is a database null.</summary>
    public bool ReturnedValueIsNull { get; set; }

    /// <summary>Gets the number of write commands (<c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>) run with <c>ExecuteNonQuery</c>.</summary>
    public int WriteNonQueries { get; private set; }

    /// <summary>Gets the number of write commands run with <c>ExecuteReader</c>.</summary>
    public int WriteReaders { get; private set; }

    public void CountWrite(string sql, bool withReader)
    {
        if (!IsWrite(sql))
        {
            return;
        }

        if (withReader)
        {
            WriteReaders++;
        }
        else
        {
            WriteNonQueries++;
        }
    }

    /// <summary>The reader of a returning write: the next scripted version, or no result set.</summary>
    public WriteReturningReader ReturnedBy(int affected)
    {
        uint?[] sets = _returnedVersions.TryDequeue(out var version) ? [version] : [];

        return new WriteReturningReader(
            sets,
            ReturnedFieldCount,
            affected,
            ReturnedColumnIsText,
            ReturnedValueIsNull
        );
    }

    /// <summary>The reader of a batch: one result set for each returning command that has a scripted version.</summary>
    public WriteReturningReader ReturnedByBatch(int returningCommands, int affected)
    {
        var sets = new List<uint?>();

        for (var index = 0; index < returningCommands; index++)
        {
            if (_returnedVersions.TryDequeue(out var version))
            {
                sets.Add(version);
            }
        }

        return new WriteReturningReader(
            [.. sets],
            ReturnedFieldCount,
            affected,
            ReturnedColumnIsText,
            ReturnedValueIsNull
        );
    }

    /// <summary>Whether a statement returns the generated version, which is what the fake reader serves.</summary>
    public static bool IsReturning(string sql) =>
        sql.EndsWith(" RETURNING \"xmin\"", StringComparison.Ordinal);

    private static bool IsWrite(string sql) =>
        sql.StartsWith("INSERT", StringComparison.Ordinal)
        || sql.StartsWith("UPDATE", StringComparison.Ordinal)
        || sql.StartsWith("DELETE", StringComparison.Ordinal);

    /// <summary>Scripts the next query to return no row, and no column.</summary>
    public void ReturnsNoRow() => _results.Enqueue(new RowReader([], hasRow: false));

    /// <summary>
    /// Scripts the next query to return no order line: the load of the lines of an order that a
    /// delete cascades to (ADR-0009, Decision 5).
    /// </summary>
    public void ReturnsNoOrderLines() =>
        ReturnsNoRow(["id", "description", "quantity", "order_id"]);

    /// <summary>Scripts the next query to return no row of the named columns.</summary>
    public void ReturnsNoRow(IReadOnlyList<string> columns) =>
        _results.Enqueue(
            new RowReader([.. columns.Select(name => (name, (object?)null))], hasRow: false)
        );

    /// <summary>
    /// Makes a command fail when it executes, after <paramref name="successes"/> more succeed; each
    /// command of a batch counts.
    /// </summary>
    /// <param name="successes">The commands that succeed first.</param>
    /// <param name="failure">
    /// The exception to throw; by default an <see cref="InvalidOperationException"/> naming the SQL.
    /// </param>
    /// <param name="breaksConnection">
    /// Whether the failure also breaks the connection, as a network failure would, so it is no
    /// longer open; otherwise it stays open.
    /// </param>
    public void FailsCommand(
        int successes = 0,
        Exception? failure = null,
        bool breaksConnection = false
    )
    {
        _commandsBeforeFailure = successes;
        _failure = failure;
        _failureBreaksConnection = breaksConnection;
    }

    /// <summary>
    /// Scripts the rows the next write commands affect, one number per command in execution order; a
    /// command with none scripted affects one row.
    /// </summary>
    /// <param name="rows">The affected-row counts.</param>
    public void AffectsRows(params int[] rows)
    {
        foreach (var count in rows)
        {
            _affectedRows.Enqueue(count);
        }
    }

    /// <summary>The rows the command that just executed affected.</summary>
    public int NextAffectedRows() => _affectedRows.TryDequeue(out var rows) ? rows : 1;

    /// <summary>Makes the next connection open throw, as a database that is down would.</summary>
    public void FailsOpen() => _failsOpen = true;

    /// <summary>
    /// Makes the next connection open throw <see cref="OperationCanceledException"/>, as a caller
    /// that gives up before the connection opened would.
    /// </summary>
    public void CancelsOpen() => _cancelsOpen = true;

    /// <summary>Makes the next transaction commit throw.</summary>
    public void FailsCommit() => _failsCommit = true;

    /// <summary>Makes the next transaction rollback throw.</summary>
    public void FailsRollback() => _failsRollback = true;

    /// <summary>Makes the next transaction dispose throw.</summary>
    public void FailsTransactionDispose() => _failsTransactionDispose = true;

    /// <summary>Makes every command and batch dispose throw, once counted.</summary>
    public void FailsStatementDispose() => _failsStatementDispose = true;

    /// <summary>Makes the next command or batch throw when it is given its transaction.</summary>
    public void FailsEnlist() => _failsEnlist = true;

    /// <summary>
    /// Cancels <paramref name="source"/> once the next connection opened, as a caller that gives up
    /// while the connection is being opened would.
    /// </summary>
    /// <param name="source">The source of the token the caller passed.</param>
    public void CancelsOnOpen(CancellationTokenSource source) => _cancelsOnOpen = source;

    public void RecordEvent(string name) => _events.Add(name);

    public void ConnectionCreated() => ConnectionsCreated++;

    public void Open()
    {
        ThrowIfInjected(ref _failsOpen, "open");

        if (_cancelsOpen)
        {
            _cancelsOpen = false;
            _events.Add("open-cancelled");

            throw new OperationCanceledException("Injected open cancellation.");
        }

        _events.Add("open");
        _cancelsOnOpen?.Cancel();
        _cancelsOnOpen = null;
    }

    /// <summary>Throws what Npgsql throws when a command is given a transaction that completed.</summary>
    public static void ThrowIfCompleted(System.Data.Common.DbTransaction? transaction)
    {
        if (transaction is FakeTransaction { Completed: true })
        {
            throw new InvalidOperationException("Transaction is already completed");
        }
    }

    public void Enlist() => ThrowIfInjected(ref _failsEnlist, "enlist");

    public void DisposeStatement()
    {
        StatementsDisposed++;

        if (_failsStatementDispose)
        {
            throw new InvalidOperationException("Injected statement dispose failure.");
        }
    }

    public void Commit()
    {
        ThrowIfInjected(ref _failsCommit, "commit");
        _events.Add("commit");
        _persisted.AddRange(_uncommitted);
        _uncommitted.Clear();
    }

    public void Rollback()
    {
        ThrowIfInjected(ref _failsRollback, "rollback");
        _events.Add("rollback");
        _uncommitted.Clear();
    }

    public void Execute(ExecutedCommand command)
    {
        ThrowIfInjected(command);
        _commands.Add(command);
        (command.InTransaction ? _uncommitted : _persisted).Add(command);
    }

    /// <summary>
    /// Executes a batch in one round trip. Inside a transaction its commands join it; outside one,
    /// they persist only if every command succeeds, so a failure applies none of them.
    /// </summary>
    public void ExecuteBatch(IReadOnlyList<ExecutedCommand> commands)
    {
        var applied = new List<ExecutedCommand>(commands.Count);

        Batches++;

        foreach (var command in commands)
        {
            ThrowIfInjected(command);
            _commands.Add(command);
            (command.InTransaction ? _uncommitted : applied).Add(command);
        }

        _persisted.AddRange(applied);
    }

    public void DisposeTransaction() => ThrowIfInjected(ref _failsTransactionDispose, "dispose");

    public RowReader NextResult() =>
        _results.TryDequeue(out var result)
            ? result
            : throw new InvalidOperationException("No result was scripted for this query.");

    private void ThrowIfInjected(ExecutedCommand command)
    {
        if (_commandsBeforeFailure == 0)
        {
            _commandsBeforeFailure = -1;

            if (_failureBreaksConnection)
            {
                ConnectionBroken = true;
                _events.Add("broken");
            }

            throw _failure ?? new InvalidOperationException($"Injected failure for: {command.Sql}");
        }

        if (_commandsBeforeFailure > 0)
        {
            _commandsBeforeFailure--;
        }
    }

    private void ThrowIfInjected(ref bool failure, string operation)
    {
        if (!failure)
        {
            return;
        }

        failure = false;
        _events.Add($"{operation}-failed");

        throw new InvalidOperationException($"Injected {operation} failure.");
    }
}

/// <summary>
/// One executed command: its SQL, its parameters, whether it ran in a transaction and whether it
/// was one command of a batch.
/// </summary>
internal sealed record ExecutedCommand(
    string Sql,
    IReadOnlyList<BoundParameter> Parameters,
    bool InTransaction,
    bool InBatch = false
)
{
    public string ParameterText => string.Join(" | ", Parameters);
}
