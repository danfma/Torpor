using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Diagnostics;

/// <summary>
/// The statements one data source sent to PostgreSQL, taken from Npgsql's own command logging
/// (<see cref="NpgsqlEventId.ExecutingCommand"/>), so it records what the driver executed, not what
/// Torpor meant to. One log per data source keeps parallel scenarios apart.
/// </summary>
internal sealed class CommandLog : ILoggerFactory
{
    private readonly ConcurrentQueue<string> _statements = new();

    /// <summary>Gets the statements, one per line, in execution order.</summary>
    public string Statements => string.Join('\n', _statements);

    public ILogger CreateLogger(string categoryName) => new StatementLogger(_statements);

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }

    private sealed class StatementLogger(ConcurrentQueue<string> statements) : ILogger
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
            if (
                eventId.Id != NpgsqlEventId.ExecutingCommand
                || state is not IReadOnlyList<KeyValuePair<string, object?>> fields
            )
            {
                return;
            }

            foreach (var field in fields)
            {
                if (field is { Key: "CommandText", Value: string statement })
                {
                    statements.Enqueue(statement);
                }
            }
        }
    }
}
