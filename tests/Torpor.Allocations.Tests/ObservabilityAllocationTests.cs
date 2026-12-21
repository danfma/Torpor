using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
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
using TUnit.Assertions.Enums;

namespace Torpor.Allocations.Tests;

/// <summary>
/// The zero-cost guarantee of statement observability (ADR-0028, Decision 7): with a logger whose
/// statement log is off and no activity or meter listener, a read and a flush allocate exactly what
/// they allocate with a factory that has no logger at all, and the connection's statement calls
/// allocate nothing. The tests that attach an activity or meter listener scope it inside the test
/// and verify no activity listener remains afterward; every test of this project runs alone.
/// </summary>
[NotInParallel]
public sealed class ObservabilityAllocationTests
{
    private const int Warmups = 4;
    private const int Tags = 10;

    private const string WhenAPinMoves =
        "The bytes of an unobserved async flush or read moved: if the change is legitimate, update "
        + "the pin; if it came with observation, the zero-cost guarantee (ADR-0028, Decision 7) broke.";

    // Measured on this branch over the scripted driver (completes synchronously), no listener.
    private const long AsyncFlushBytes = 1272;
    // The read builds the type's entry table, which counts its forgotten entries for compaction
    // since ADR-0031: 8 bytes more than before.
#if NET11_0_OR_GREATER
    // The same read allocates 80 bytes less on net11.0 (measured; the runtime differs, not Torpor).
    private const long AsyncReadBytes = 9152;
#else
    private const long AsyncReadBytes = 9232;
#endif

    [Test]
    public async Task TheStatementCallsOfTheConnectionAllocateNothingWhenNothingObserves()
    {
        await NoListenerIsAttached();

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
        await NoListenerIsAttached();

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
        await NoListenerIsAttached();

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
        await NoListenerIsAttached();

        var unobserved = ReadBytes(SessionDiagnostics.None);
        var off = ReadBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) }
        );

        await Assert.That(off).IsEqualTo(unobserved);
    }

    [Test]
    public async Task TheMeasurementSeesTheObserverWhenAListenerIsAttached()
    {
        await NoListenerIsAttached();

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

    [Test]
    public async Task AnAsyncFlushWithTheStatementLogOffAllocatesExactlyItsPinnedBytes()
    {
        await NoListenerIsAttached();

        var unobserved = FlushBytes(SessionDiagnostics.None, batches: true, asynchronous: true);
        var off = FlushBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) },
            batches: true,
            asynchronous: true
        );

        await Assert.That(off).IsEqualTo(unobserved);
        await Assert.That(off).IsEqualTo(AsyncFlushBytes).Because(WhenAPinMoves);
    }

    [Test]
    public async Task AnAsyncReadWithTheStatementLogOffAllocatesExactlyItsPinnedBytes()
    {
        await NoListenerIsAttached();

        var unobserved = ReadBytes(SessionDiagnostics.None, asynchronous: true);
        var off = ReadBytes(
            new SessionDiagnostics { LoggerFactory = new LevelLog(LogLevel.Information) },
            asynchronous: true
        );

        await Assert.That(off).IsEqualTo(unobserved);
        await Assert.That(off).IsEqualTo(AsyncReadBytes).Because(WhenAPinMoves);
    }

    [Test]
    public async Task AMeterListenerAloneObservesTheFlush()
    {
        await NoListenerIsAttached();

        var statements = new List<int>();

        using (var listener = new MeterListener())
        {
            listener.InstrumentPublished = (instrument, meter) =>
            {
                if (
                    instrument.Meter.Name == TorporDiagnostics.MeterName
                    && instrument.Name == TorporDiagnostics.FlushStatementsInstrument
                )
                {
                    meter.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<int>((_, value, _, _) => statements.Add(value));
            listener.Start();

            var factory = Factory(
                new ScriptedDriver { SupportsBatches = true },
                SessionDiagnostics.None
            );

            using var session = factory.OpenSession();

            session.Add(new Tag(Guid.NewGuid(), "one"));
            session.Add(new Tag(Guid.NewGuid(), "two"));
            session.Flush();
        }

        await NoListenerIsAttached();
        await Assert.That(statements).IsEquivalentTo([2], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SessionObservationCancelReversesSingleAndBatchFlushCountsWhenOnlyMetricsListen()
    {
        await NoListenerIsAttached();

        var statements = new List<int>();

        using (var listener = new MeterListener())
        {
            listener.InstrumentPublished = (instrument, meter) =>
            {
                if (
                    instrument.Meter.Name == TorporDiagnostics.MeterName
                    && instrument.Name == TorporDiagnostics.FlushStatementsInstrument
                )
                {
                    meter.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<int>((_, value, _, _) => statements.Add(value));
            listener.Start();

            await NoListenerIsAttached();

            var observation = new SessionObservation(StatementObserver.Off);
            var driver = new ScriptedDriver { SupportsBatches = true };
            using var connection = new ScriptedConnection(driver);
            using var keptCommand = connection.CreateCommand();
            using var canceledCommand = connection.CreateCommand();
            using var canceledBatch = connection.CreateBatch();

            canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());
            canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());
            canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());

            observation.BeginFlush();
            observation.Begin(keptCommand, inTransaction: true);
            observation.EndAffected(1, inTransaction: true);
            observation.Begin(canceledCommand, inTransaction: true);
            observation.Cancel();
            observation.Begin(canceledBatch, inTransaction: true);
            observation.Cancel();
            observation.EndFlush(trackedEntities: 1, failure: null);
        }

        await NoListenerIsAttached();
        await Assert.That(statements).IsEquivalentTo([1], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SessionObservationMismatchedClosesKeepActiveStatementCountForCancelWhenOnlyMetricsListen()
    {
        await NoListenerIsAttached();

        var statements = new List<int>();

        using (var listener = new MeterListener())
        {
            listener.InstrumentPublished = (instrument, meter) =>
            {
                if (
                    instrument.Meter.Name == TorporDiagnostics.MeterName
                    && instrument.Name == TorporDiagnostics.FlushStatementsInstrument
                )
                {
                    meter.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<int>((_, value, _, _) => statements.Add(value));
            listener.Start();

            await NoListenerIsAttached();

            var observation = new SessionObservation(StatementObserver.Off);
            var driver = new ScriptedDriver { SupportsBatches = true };
            using var connection = new ScriptedConnection(driver);
            using var activeCommand = connection.CreateCommand();
            using var activeBatch = connection.CreateBatch();
            using var otherBatch = connection.CreateBatch();

            activeBatch.BatchCommands.Add(activeBatch.CreateBatchCommand());
            activeBatch.BatchCommands.Add(activeBatch.CreateBatchCommand());
            otherBatch.BatchCommands.Add(otherBatch.CreateBatchCommand());

            observation.BeginFlush();
            observation.Begin(activeBatch, inTransaction: true);
            observation.EndBatch(otherBatch, inTransaction: true);
            observation.EndRead(inTransaction: true);
            observation.EndAffected(1, inTransaction: true);
            observation.Cancel();
            observation.EndFlush(trackedEntities: 1, failure: null);

            await Assert.That(statements).IsEmpty();

            observation.BeginFlush();
            observation.Begin(activeCommand, inTransaction: true);
            observation.EndBatch(null!, inTransaction: true);
            observation.EndBatch(otherBatch, inTransaction: true);
            observation.Cancel();
            observation.EndFlush(trackedEntities: 1, failure: null);

            await Assert.That(statements).IsEmpty();

            // Matched closes clear _countedFlushStatements so a subsequent Cancel does not subtract them.
            observation.BeginFlush();
            observation.Begin(activeCommand, inTransaction: true);
            observation.EndRead(inTransaction: true);
            observation.Cancel();
            observation.Begin(activeCommand, inTransaction: true);
            observation.EndAffected(1, inTransaction: true);
            observation.Cancel();
            observation.Begin(activeBatch, inTransaction: true);
            observation.EndBatch(activeBatch, inTransaction: true);
            observation.Cancel();
            observation.EndFlush(trackedEntities: 1, failure: null);
        }

        await NoListenerIsAttached();
        await Assert.That(statements).IsEquivalentTo([4], CollectionOrdering.Matching);
    }

    private static async Task NoListenerIsAttached() =>
        // The precondition of every measurement here (see NoReporterListener).
        await Assert.That(TorporTelemetry.Source.HasListeners()).IsFalse();

    private static long FlushBytes(
        SessionDiagnostics diagnostics,
        bool batches,
        int count = Tags,
        bool asynchronous = false
    )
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

            return FlushMeter.BytesAllocatedBy(
                asynchronous
                    ? () => session.FlushAsync().AsTask().GetAwaiter().GetResult()
                    : session.Flush
            );
        }

        return Smallest(Once);
    }

    private static long ReadBytes(SessionDiagnostics diagnostics, bool asynchronous = false)
    {
        var driver = new ScriptedDriver { RecordsEvents = false };
        var factory = Factory(driver, diagnostics);

        long Once()
        {
            var id = Guid.NewGuid();

            driver.ReaderFor = _ => TagRow(id);

            using var session = factory.OpenSession();

            return FlushMeter.BytesAllocatedBy(
                asynchronous
                    ? () => session.GetAsync<Tag, Guid>(id).AsTask().GetAwaiter().GetResult()
                    : () => session.Get<Tag, Guid>(id)
            );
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
