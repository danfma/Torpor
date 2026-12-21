using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// The instruments of the <c>Torpor</c> meter (ADR-0028, Decision 6). A meter listener sees the
/// whole process, so these tests run alone.
/// </summary>
[NotInParallel]
public sealed class FlushMetricsTests
{
    [Test]
    public async Task AFlushRecordsItsStatementsAndTheEntitiesItsSessionTracks()
    {
        using var meter = new MeasurementCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "loaded");

        using var session = notes.Factory.OpenSession();

        _ = session.Get<Note, int>(1);
        session.Add(new Note(2, "two"));
        session.Add(new Note(3, "three"));
        session.Flush();

        await Assert
            .That(meter.Of(TorporDiagnostics.FlushStatementsInstrument))
            .IsEquivalentTo(new long[] { 2 }, CollectionOrdering.Matching);
        await Assert
            .That(meter.Of(TorporDiagnostics.FlushTrackedEntitiesInstrument))
            .IsEquivalentTo(new long[] { 3 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task AFlushWithNothingToWriteRecordsNothing()
    {
        using var meter = new MeasurementCapture();
        var notes = new ObservedNotes();

        using var session = notes.Factory.OpenSession();

        session.Flush();

        await Assert.That(meter.Of(TorporDiagnostics.FlushStatementsInstrument)).IsEmpty();
    }

    [Test]
    public async Task AFlushThatFailsBeforeSendingAStatementRecordsNothing()
    {
        using var meter = new MeasurementCapture();
        using var capture = new ActivityCapture();
        var notes = new ObservedNotes();

        notes.Driver.FailsOpen = true;

        using var session = notes.Factory.OpenSession();

        session.Add(new Note(1, "one"));

        await Assert.That(session.Flush).Throws<InvalidOperationException>();

        var flush = capture.Flushes.Single();

        await Assert.That(meter.Of(TorporDiagnostics.FlushStatementsInstrument)).IsEmpty();
        await Assert.That(meter.Of(TorporDiagnostics.FlushTrackedEntitiesInstrument)).IsEmpty();
        await Assert.That(flush.Status).IsEqualTo(System.Diagnostics.ActivityStatusCode.Error);
        await Assert.That(flush.GetTagItem("torpor.flush.statements")).IsEqualTo(0);
    }

    [Test]
    public async Task AStaleWriteIsCountedWithItsEntityType()
    {
        using var meter = new MeasurementCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();

        var note = session.Get<Note, int>(1)!;

        notes.Driver.AffectedFor = _ => 0;
        note.Text = "changed";

        await Assert.That(session.Flush).Throws<StaleObjectStateException>();

        var stale = meter.Tagged(TorporDiagnostics.StaleObjectFailuresInstrument);

        await Assert.That(stale.Count).IsEqualTo(1);
        await Assert.That(stale[0].Value).IsEqualTo(1);
        await Assert.That(stale[0].EntityType).IsEqualTo(typeof(Note).FullName);
        await Assert
            .That(meter.Of(TorporDiagnostics.FlushStatementsInstrument))
            .IsEquivalentTo(new long[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SessionObservationCancelReversesSingleAndBatchFlushCountsWhenOnlyMetricsListen()
    {
        using var meter = new MeasurementCapture();
        var observation = new SessionObservation(StatementObserver.Off);
        var driver = new Torpor.Tests.Sessions.Fakes.ScriptedDriver { SupportsBatches = true };
        using var connection = new Torpor.Tests.Sessions.Fakes.ScriptedConnection(driver);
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

        await Assert
            .That(meter.Of(TorporDiagnostics.FlushStatementsInstrument))
            .IsEquivalentTo(new long[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SessionObservationCancelReversesCountEvenAfterAnAbandonedStatement()
    {
        using var meter = new MeasurementCapture();

        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == TorporDiagnostics.ActivitySourceName,
            Sample = (ref _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
        };

        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var observation = new SessionObservation(StatementObserver.Off);
        var driver = new Torpor.Tests.Sessions.Fakes.ScriptedDriver { SupportsBatches = true };
        using var connection = new Torpor.Tests.Sessions.Fakes.ScriptedConnection(driver);
        using var abandonedCommand = connection.CreateCommand();
        using var canceledBatch = connection.CreateBatch();

        canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());
        canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());
        canceledBatch.BatchCommands.Add(canceledBatch.CreateBatchCommand());

        observation.BeginFlush();
        observation.Begin(abandonedCommand, inTransaction: true);
        observation.Begin(canceledBatch, inTransaction: true);
        observation.Cancel();
        observation.EndFlush(trackedEntities: 1, failure: null);

        await Assert
            .That(meter.Of(TorporDiagnostics.FlushStatementsInstrument))
            .IsEquivalentTo(new long[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SessionObservationMismatchedClosesKeepActiveStatementCountForCancel()
    {
        using var meter = new MeasurementCapture();

        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == TorporDiagnostics.ActivitySourceName,
            Sample = (ref _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
        };

        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var observation = new SessionObservation(StatementObserver.Off);
        var driver = new Torpor.Tests.Sessions.Fakes.ScriptedDriver { SupportsBatches = true };
        using var connection = new Torpor.Tests.Sessions.Fakes.ScriptedConnection(driver);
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

        await Assert.That(meter.Of(TorporDiagnostics.FlushStatementsInstrument)).IsEmpty();
    }

    [Test]
    public async Task SessionObservationMismatchedClosesKeepActiveStatementCountForCancelWhenOnlyMetricsListen()
    {
        using var meter = new MeasurementCapture();
        var observation = new SessionObservation(StatementObserver.Off);
        var driver = new Torpor.Tests.Sessions.Fakes.ScriptedDriver { SupportsBatches = true };
        using var connection = new Torpor.Tests.Sessions.Fakes.ScriptedConnection(driver);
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

        await Assert.That(meter.Of(TorporDiagnostics.FlushStatementsInstrument)).IsEmpty();
    }

    [Test]
    public async Task AStaleLockOfALoadedEntityIsCounted()
    {
        using var meter = new MeasurementCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text");

        using var session = notes.Factory.OpenSession();
        using var transaction = session.BeginTransaction();

        var note = session.Get<Note, int>(1)!;

        // The verification under the lock finds no row with the loaded version.
        notes.Driver.ReaderFor = _ => NoRow();

        await Assert
            .That(() => session.Lock(note, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(meter.Tagged(TorporDiagnostics.StaleObjectFailuresInstrument).Count)
            .IsEqualTo(1);
    }

    [Test]
    public async Task AStaleRowOfALockedCriteriaIsCounted()
    {
        using var meter = new MeasurementCapture();
        var notes = new ObservedNotes();

        notes.ReturnsNote(1, "text", version: 0);

        using var session = notes.Factory.OpenSession();
        using var transaction = session.BeginTransaction();

        _ = session.Get<Note, int>(1);

        // The locked read returns the tracked row with another version.
        notes.ReturnsNote(1, "text", version: 5);

        await Assert
            .That(() => session.Query<Note>().SetLockMode(LockMode.Upgrade).List())
            .Throws<StaleObjectStateException>();

        var stale = meter.Tagged(TorporDiagnostics.StaleObjectFailuresInstrument);

        await Assert.That(stale.Count).IsEqualTo(1);
        await Assert.That(stale[0].EntityType).IsEqualTo(typeof(Note).FullName);
    }

    private static System.Data.DataTableReader NoRow()
    {
        var table = new System.Data.DataTable();

        table.Columns.Add("id", typeof(int));

        return table.CreateDataReader();
    }

    private sealed class MeasurementCapture : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentQueue<(
            string Instrument,
            long Value,
            string? EntityType
        )> _measurements = new();

        public MeasurementCapture()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == TorporDiagnostics.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };

            _listener.SetMeasurementEventCallback<int>(
                (instrument, value, tags, _) => Record(instrument, value, tags)
            );
            _listener.SetMeasurementEventCallback<long>(
                (instrument, value, tags, _) => Record(instrument, value, tags)
            );
            _listener.Start();
        }

        public IReadOnlyList<long> Of(string instrument) =>
            [.. _measurements.Where(m => m.Instrument == instrument).Select(m => m.Value)];

        public IReadOnlyList<(long Value, string? EntityType)> Tagged(string instrument) =>
            [
                .. _measurements
                    .Where(m => m.Instrument == instrument)
                    .Select(m => (m.Value, m.EntityType)),
            ];

        public void Dispose() => _listener.Dispose();

        private void Record(
            Instrument instrument,
            long value,
            ReadOnlySpan<KeyValuePair<string, object?>> tags
        )
        {
            string? entityType = null;

            foreach (var tag in tags)
            {
                if (tag.Key == "torpor.entity.type")
                {
                    entityType = tag.Value as string;
                }
            }

            _measurements.Enqueue((instrument.Name, value, entityType));
        }
    }
}
