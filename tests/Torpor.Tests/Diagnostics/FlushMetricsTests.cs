using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions;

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
            .IsEquivalentTo(new long[] { 2 });
        await Assert
            .That(meter.Of(TorporDiagnostics.FlushTrackedEntitiesInstrument))
            .IsEquivalentTo(new long[] { 3 });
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
            .IsEquivalentTo(new long[] { 1 });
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
