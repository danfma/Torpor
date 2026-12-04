using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Diagnostics;

/// <summary>
/// The statements one data source sent to PostgreSQL, taken from Npgsql's own logging, so it
/// records what the driver executed, not what Torpor meant to: each command
/// (<see cref="NpgsqlEventId.ExecutingCommand"/>), each batch (the same event, with its statements
/// in a <c>BatchCommands</c> field) as one <c>BATCH</c> line, since it is one round trip, and each
/// transaction the driver started, committed or rolled back, as <c>BEGIN</c>, <c>COMMIT</c> and
/// <c>ROLLBACK</c>. One log per data source keeps parallel scenarios apart.
/// </summary>
internal sealed class CommandLog : ILoggerFactory
{
    private readonly ConcurrentQueue<string> _statements = new();

    /// <summary>
    /// Gets the statements, one round trip per line, in execution order. A batch is
    /// <c>BATCH</c> followed by its statements, separated by <c>"; "</c>.
    /// </summary>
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
            if (TransactionStatement(eventId.Id) is { } transactionStatement)
            {
                statements.Enqueue(transactionStatement);

                return;
            }

            if (
                eventId.Id != NpgsqlEventId.ExecutingCommand
                || state is not IReadOnlyList<KeyValuePair<string, object?>> fields
            )
            {
                return;
            }

            foreach (var field in fields)
            {
                if (Statement(field) is { } statement)
                {
                    statements.Enqueue(statement);
                }
            }
        }

        /// <summary>
        /// Reads a command's text, or a batch's statements as Npgsql 11 logs them without parameter
        /// logging: a <c>string[]</c> in <c>BatchCommands</c>.
        /// </summary>
        private static string? Statement(KeyValuePair<string, object?> field) =>
            field switch
            {
                { Key: "CommandText", Value: string statement } => statement,
                { Key: "BatchCommands", Value: string[] batch } => "BATCH "
                    + string.Join("; ", batch),
                _ => null,
            };

        private static string? TransactionStatement(int eventId) =>
            eventId switch
            {
                NpgsqlEventId.StartedTransaction => "BEGIN",
                NpgsqlEventId.CommittedTransaction => "COMMIT",
                NpgsqlEventId.RolledBackTransaction => "ROLLBACK",
                _ => null,
            };
    }
}
