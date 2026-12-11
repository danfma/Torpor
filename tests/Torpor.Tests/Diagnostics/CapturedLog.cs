using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Torpor.Tests.Diagnostics;

/// <summary>One event the statement log wrote.</summary>
internal sealed record CapturedEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    IReadOnlyDictionary<string, object?> Fields,
    Exception? Exception
);

/// <summary>
/// A logger factory that keeps every event at or above a level, per factory, so parallel tests stay
/// apart. It can also throw from <c>Log</c>, to prove an observer never changes an outcome.
/// </summary>
internal sealed class CapturedLog(LogLevel minimum = LogLevel.Trace) : ILoggerFactory
{
    private readonly ConcurrentQueue<CapturedEntry> _entries = new();

    public LogLevel Minimum { get; set; } = minimum;

    public bool Throws { get; set; }

    /// <summary>Gets or sets whether <c>IsEnabled</c> throws, as Microsoft's aggregate logger does when a provider throws.</summary>
    public bool ThrowsOnIsEnabled { get; set; }

    public IReadOnlyList<CapturedEntry> Entries => [.. _entries];

    public IReadOnlyList<CapturedEntry> WithEvent(int id) =>
        [.. _entries.Where(entry => entry.EventId.Id == id)];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }

    private sealed class Logger(CapturedLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            log.ThrowsOnIsEnabled
                ? throw new AggregateException(
                    new InvalidOperationException("Injected IsEnabled failure.")
                )
                : logLevel >= log.Minimum;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (log.Throws)
            {
                throw new InvalidOperationException("Injected logger failure.");
            }

            if (!IsEnabled(logLevel))
            {
                return;
            }

            var fields = new Dictionary<string, object?>();

            if (state is IReadOnlyList<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    fields[pair.Key] = pair.Value;
                }
            }

            log._entries.Enqueue(
                new CapturedEntry(
                    category,
                    logLevel,
                    eventId,
                    formatter(state, exception),
                    fields,
                    exception
                )
            );
        }
    }
}
