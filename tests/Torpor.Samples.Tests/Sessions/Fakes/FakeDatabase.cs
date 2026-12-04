using System;
using System.Collections.Generic;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// The in-memory database behind the fake ADO.NET classes: it records every executed command and
/// every connection and transaction event, keeps the commands that survived (committed, or run
/// outside a transaction), and answers queries from a script of results.
/// </summary>
internal sealed class FakeDatabase
{
    private readonly Queue<RowReader> _results = new();
    private readonly List<ExecutedCommand> _commands = [];
    private readonly List<ExecutedCommand> _persisted = [];
    private readonly List<ExecutedCommand> _uncommitted = [];
    private readonly List<string> _events = [];

    private int _commandsBeforeFailure = -1;
    private Exception? _failure;
    private bool _failureBreaksConnection;
    private bool _failsOpen;
    private bool _failsCommit;
    private bool _failsRollback;
    private bool _failsTransactionDispose;

    /// <summary>Gets every executed command, in order, including those a rollback undid.</summary>
    public IReadOnlyList<ExecutedCommand> Commands => _commands;

    /// <summary>Gets the commands whose effect survived: committed, or run outside a transaction.</summary>
    public IReadOnlyList<ExecutedCommand> Persisted => _persisted;

    /// <summary>Gets the connection and transaction events, in order: open, begin, commit, rollback, broken, close.</summary>
    public string Events => string.Join(",", _events);

    /// <summary>Gets a value indicating whether an injected failure broke the connection.</summary>
    public bool ConnectionBroken { get; private set; }

    /// <summary>Scripts the next query to return one row.</summary>
    public void ReturnsRow(IReadOnlyList<(string Name, object? Value)> columns) =>
        _results.Enqueue(new RowReader(columns));

    /// <summary>Scripts the next query to return no row.</summary>
    public void ReturnsNoRow() => _results.Enqueue(new RowReader([], hasRow: false));

    /// <summary>Makes a command fail when it executes, after <paramref name="successes"/> more succeed.</summary>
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

    /// <summary>Makes the next connection open throw, as a database that is down would.</summary>
    public void FailsOpen() => _failsOpen = true;

    /// <summary>Makes the next transaction commit throw.</summary>
    public void FailsCommit() => _failsCommit = true;

    /// <summary>Makes the next transaction rollback throw.</summary>
    public void FailsRollback() => _failsRollback = true;

    /// <summary>Makes the next transaction dispose throw.</summary>
    public void FailsTransactionDispose() => _failsTransactionDispose = true;

    public void RecordEvent(string name) => _events.Add(name);

    public void Open()
    {
        ThrowIfInjected(ref _failsOpen, "open");
        _events.Add("open");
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

        _commands.Add(command);
        (command.InTransaction ? _uncommitted : _persisted).Add(command);
    }

    public void DisposeTransaction() => ThrowIfInjected(ref _failsTransactionDispose, "dispose");

    public RowReader NextResult() =>
        _results.TryDequeue(out var result)
            ? result
            : throw new InvalidOperationException("No result was scripted for this query.");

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

/// <summary>One executed command: its SQL, its parameters and whether it ran in a transaction.</summary>
internal sealed record ExecutedCommand(
    string Sql,
    IReadOnlyList<BoundParameter> Parameters,
    bool InTransaction
)
{
    public string ParameterText => string.Join(" | ", Parameters);
}
