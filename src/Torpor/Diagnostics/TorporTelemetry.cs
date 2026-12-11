using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Torpor.Diagnostics;

/// <summary>
/// The process-wide activity source and meter of Torpor (ADR-0028, Decisions 5 and 6), with the
/// instruments. Every recording checks its listener first, so nothing is paid without one.
/// </summary>
internal static class TorporTelemetry
{
    private static readonly string? Version = typeof(TorporTelemetry)
        .Assembly.GetName()
        .Version?.ToString();

    /// <summary>Gets the source of the statement and flush activities.</summary>
    public static ActivitySource Source { get; } =
        new(TorporDiagnostics.ActivitySourceName, Version);

    private static readonly Meter Meter = new(TorporDiagnostics.MeterName, Version);

    /// <summary>Gets the histogram of the statements each flush sent.</summary>
    public static Histogram<int> FlushStatements { get; } =
        Meter.CreateHistogram<int>(
            TorporDiagnostics.FlushStatementsInstrument,
            "{statement}",
            "The statements a flush sent."
        );

    /// <summary>Gets the histogram of the entities a session tracked when a flush ended.</summary>
    public static Histogram<int> FlushTrackedEntities { get; } =
        Meter.CreateHistogram<int>(
            TorporDiagnostics.FlushTrackedEntitiesInstrument,
            "{entity}",
            "The entities a session tracked when one of its flushes ended."
        );

    /// <summary>Gets the counter of the stale-object failures Torpor raised.</summary>
    public static Counter<long> StaleObjectFailures { get; } =
        Meter.CreateCounter<long>(
            TorporDiagnostics.StaleObjectFailuresInstrument,
            "{failure}",
            "The stale-object failures Torpor raised: a write, a lock or a version check that found another version."
        );

    /// <summary>Gets whether a flush is worth observing: a listener of the source or of a flush instrument.</summary>
    public static bool ObservesFlushes =>
        Source.HasListeners() || FlushStatements.Enabled || FlushTrackedEntities.Enabled;

    /// <summary>Counts one stale-object failure of an entity type, when a listener is attached.</summary>
    /// <param name="entityType">The entity whose row was stale.</param>
    public static void StaleObject(Type entityType)
    {
        if (!StaleObjectFailures.Enabled)
        {
            return;
        }

        try
        {
            StaleObjectFailures.Add(
                1,
                new KeyValuePair<string, object?>("torpor.entity.type", entityType.FullName)
            );
        }
        catch (Exception)
        {
            // An observer never changes an outcome (ADR-0028, Decision 4): the stale failure is about to propagate.
        }
    }
}
