using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;

namespace Torpor.Npgsql.Scenarios.Inheritance;

/// <summary>Keeps the text of every statement a session executed on its own, outside a batch.</summary>
internal sealed class ExecutedStatementLog : ILoggerFactory, ILogger
{
    private readonly ConcurrentQueue<string> _commands = new();

    public IReadOnlyList<string> Commands => [.. _commands];

    public int ColumnArrayUpdates =>
        _commands.Count(command => command.Contains("unnest(", StringComparison.Ordinal));

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        if (
            eventId.Id == TorporDiagnostics.StatementExecutedEventId
            && state is IReadOnlyList<KeyValuePair<string, object?>> pairs
            && pairs.FirstOrDefault(pair => pair.Key == "Statement").Value is string statement
        )
        {
            _commands.Enqueue(statement);
        }
    }
}
