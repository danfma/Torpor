using System;
using System.Data;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// The zero-cost guarantee of statement observability (ADR-0028, Decision 7): with a logger whose
/// statement log is off and no activity or meter listener, a read and a flush allocate exactly what
/// they allocate with a factory that has no logger at all, and the connection's statement calls
/// allocate nothing. Only the last test attaches a listener, to show the measurement can see one;
/// every test of this project runs alone.
/// </summary>
[NotInParallel]
public sealed class ObservabilityAllocationTests
{
    private const int Warmups = 4;
    private const int Tags = 10;

    [Test]
    public async Task NoActivityListenerIsAttachedWhileTheseTestsMeasure()
    {
        // The precondition of every measurement here (see NoReporterListener).
        await Assert.That(TorporTelemetry.Source.HasListeners()).IsFalse();
    }

    [Test]
    public async Task TheStatementCallsOfTheConnectionAllocateNothingWhenNothingObserves()
    {
        var driver = new ScriptedDriver { RecordsEvents = false };
        var source = new ScriptedDataSource(driver);
        var observer = Observer(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) }
        );

        using var connection = new OwnedConnection(source, observer);
        using var command = connection.CreateCommand();
        using var batch = connection.CreateBatch();

        void Calls()
        {
            connection.BeginFlush();
            connection.BeginStatement(command);
            connection.RowRead();
            connection.EndStatement();
            connection.BeginStatement(command);
            connection.EndStatement(1);
            connection.BeginStatement(batch);
            connection.EndStatement(batch);

            if (connection.ObservesFlush)
            {
                connection.EndFlush(0, failure: null);
            }
        }

        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            Calls();
        }

        await Assert.That(FlushMeter.BytesAllocatedBy(Calls)).IsEqualTo(0);
    }

    [Test]
    public async Task AFlushWithTheStatementLogOffAllocatesWhatItAllocatesWithoutALogger()
    {
        var unobserved = FlushBytes(SessionDiagnostics.None, batches: true);
        var off = FlushBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) },
            batches: true
        );

        await Assert.That(off).IsEqualTo(unobserved);
    }

    [Test]
    public async Task ASingleWriteWithTheStatementLogOffAllocatesWhatItAllocatesWithoutALogger()
    {
        var unobserved = FlushBytes(SessionDiagnostics.None, batches: false, count: 1);
        var off = FlushBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Error) },
            batches: false,
            count: 1
        );

        await Assert.That(off).IsEqualTo(unobserved);
    }

    [Test]
    public async Task AReadWithTheStatementLogOffAllocatesWhatItAllocatesWithoutALogger()
    {
        var unobserved = ReadBytes(SessionDiagnostics.None);
        var off = ReadBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) }
        );

        await Assert.That(off).IsEqualTo(unobserved);
    }

    [Test]
    public async Task TheMeasurementSeesTheObserverWhenAListenerIsAttached()
    {
        var off = FlushBytes(SessionDiagnostics.None, batches: true);
        long on;

        // Safe here: every test of this project runs alone.
        using (
            var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == TorporDiagnostics.ActivitySourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                    ActivitySamplingResult.AllDataAndRecorded,
            }
        )
        {
            ActivitySource.AddActivityListener(listener);
            on = FlushBytes(SessionDiagnostics.None, batches: true);
        }

        await Assert.That(on).IsGreaterThan(off);
    }

    private static long FlushBytes(SessionDiagnostics diagnostics, bool batches, int count = Tags)
    {
        var driver = new ScriptedDriver { RecordsEvents = false, SupportsBatches = batches };
        var factory = Factory(driver, diagnostics);

        long Once()
        {
            using var session = factory.OpenSession();

            for (var index = 0; index < count; index++)
            {
                session.Add(new Tag(Guid.NewGuid(), "probe"));
            }

            return FlushMeter.BytesAllocatedBy(session.Flush);
        }

        return Smallest(Once);
    }

    private static long ReadBytes(SessionDiagnostics diagnostics)
    {
        var driver = new ScriptedDriver { RecordsEvents = false };
        var factory = Factory(driver, diagnostics);

        long Once()
        {
            var id = Guid.NewGuid();

            driver.ReaderFor = _ => TagRow(id);

            using var session = factory.OpenSession();

            return FlushMeter.BytesAllocatedBy(() => session.Get<Tag, Guid>(id));
        }

        return Smallest(Once);
    }

    private static long Smallest(Func<long> once)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            once();
        }

        return Math.Min(once(), Math.Min(once(), once()));
    }

    private static DataTableReader TagRow(Guid id)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("label", typeof(string));
        table.Rows.Add(id, "probe");

        return table.CreateDataReader();
    }

    private static SessionFactory Factory(ScriptedDriver driver, SessionDiagnostics diagnostics) =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(driver)
            )
            {
                WriteBatching = WriteBatching.Atomic,
            },
            static catalog => catalog.Add<TagPersistence, Tag, Guid, TagSnapshot>(),
            TenantIsolation.None,
            diagnostics
        );

    private static StatementObserver Observer(SessionDiagnostics diagnostics) =>
        StatementObserver.For(
            diagnostics,
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(new ScriptedDriver())
            )
        );

    /// <summary>A logger factory whose loggers are enabled from one level up and write nowhere.</summary>
    private sealed class LevelLog(LogLevel minimum) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => new Logger(minimum);

        public void AddProvider(ILoggerProvider provider) { }

        public void Dispose() { }

        private sealed class Logger(LogLevel minimum) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (IsEnabled(logLevel))
                {
                    _ = formatter(state, exception);
                }
            }
        }
    }
}
