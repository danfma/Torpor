using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Torpor.Benchmarks.Loading;

/// <summary>
/// Counts what Npgsql sends, from its own command log: one <c>ExecutingCommand</c> is one round
/// trip and one statement, one <c>ExecutingBatch</c> is one round trip and as many statements as
/// the batch holds. Transaction control (<c>BEGIN</c>, <c>COMMIT</c>) is not logged as a command and
/// is not counted; the loading cases here send none. Used only by the verification, never while
/// measuring, because logging costs time and allocations.
/// </summary>
public sealed class StatementCounter : ILoggerFactory
{
    private const string CommandCategory = "Npgsql.Command";
    private const string ExecutingCommand = "ExecutingCommand";
    private const string ExecutingBatch = "ExecutingBatch";

    private int _roundTrips;
    private int _statements;

    public int RoundTrips => Volatile.Read(ref _roundTrips);

    public int Statements => Volatile.Read(ref _statements);

    public void Reset()
    {
        Volatile.Write(ref _roundTrips, 0);
        Volatile.Write(ref _statements, 0);
    }

    public ILogger CreateLogger(string categoryName) =>
        categoryName == CommandCategory ? new CommandLog(this) : new IgnoredLog();

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }

    private void Count(int statements)
    {
        Interlocked.Increment(ref _roundTrips);
        Interlocked.Add(ref _statements, statements);
    }

    private sealed class CommandLog(StatementCounter counter) : ILogger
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
            if (eventId.Name == ExecutingCommand)
            {
                counter.Count(1);
            }
            else if (eventId.Name == ExecutingBatch)
            {
                counter.Count(StatementsOf(state));
            }
        }

        private static int StatementsOf<TState>(TState state) =>
            state is IReadOnlyList<KeyValuePair<string, object?>> values
                ? values.Count > 0 && values[0].Value is string[] commands
                    ? commands.Length
                    : throw new InvalidOperationException(
                        "Npgsql's batch log no longer carries BatchCommands as its first value."
                    )
                : throw new InvalidOperationException("Npgsql's batch log is not structured.");
    }

    private sealed class IgnoredLog : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) { }
    }
}
