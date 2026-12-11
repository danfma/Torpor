using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;

namespace Torpor.Npgsql.Scenarios.Observability;

/// <summary>One event of Torpor's statement log, with its structured fields.</summary>
internal sealed record StatementLogEntry(
    LogLevel Level,
    int EventId,
    IReadOnlyDictionary<string, object?> Fields,
    Exception? Exception
);

/// <summary>Keeps the events of Torpor's statement log category, one capture per scenario.</summary>
internal sealed class StatementLogCapture : ILoggerFactory
{
    private readonly ConcurrentQueue<StatementLogEntry> _entries = new();

    public IReadOnlyList<StatementLogEntry> Entries => [.. _entries];

    public IReadOnlyList<StatementLogEntry> WithEvent(int id) =>
        [.. _entries.Where(entry => entry.EventId == id)];

    public ILogger CreateLogger(string categoryName) =>
        categoryName == TorporDiagnostics.StatementLogCategory
            ? new Logger(_entries)
            : throw new InvalidOperationException($"Unexpected category {categoryName}.");

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }

    private sealed class Logger(ConcurrentQueue<StatementLogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            var fields = new Dictionary<string, object?>();

            if (state is IReadOnlyList<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    fields[pair.Key] = pair.Value;
                }
            }

            entries.Enqueue(new StatementLogEntry(logLevel, eventId.Id, fields, exception));
        }
    }
}
