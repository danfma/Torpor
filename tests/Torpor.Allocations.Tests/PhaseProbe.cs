using System;

namespace Torpor.Allocations.Tests;

/// <summary>
/// The attribution of one flush of N entities by phase, for the explicit report: each phase runs on
/// a session of its own (so the phases do not borrow from one another) after warm-up flushes, as the
/// smallest of several runs. It reaches into the session's private steps through
/// <see cref="PhasedSession"/>, which is why it is not part of the pinned tests.
/// </summary>
internal static class PhaseProbe
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    /// <summary>Measures the phases of one flush of <paramref name="count"/> entities.</summary>
    /// <param name="shape">The kind of entity.</param>
    /// <param name="count">How many are flushed.</param>
    /// <param name="modified">Whether they are modified entities (updates) or new ones (inserts).</param>
    /// <returns>The bytes allocated by each phase, the smallest of several runs.</returns>
    public static FlushAllocation Measure(WriteShape shape, int count, bool modified)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            RunEveryPhase(shape, count, modified);
        }

        var measured = RunEveryPhase(shape, count, modified);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            measured = FlushAllocation.Smaller(measured, RunEveryPhase(shape, count, modified));
        }

        return measured;
    }

    private static FlushAllocation RunEveryPhase(WriteShape shape, int count, bool modified)
    {
        long Phase(Stage stage, Action<PhasedSession> step) =>
            BytesAllocatedBy(shape, count, modified, stage, step);

        return new FlushAllocation(
            Add: Phase(Stage.Empty, static session => session.AddAll()),
            Cascade: Phase(Stage.Added, static session => session.Cascade()),
            Plan: Phase(Stage.Cascaded, static session => session.Plan()),
            Bind: Phase(Stage.Planned, static session => session.Bind()),
            BindNpgsql: Phase(Stage.Planned, static session => session.BindToNpgsql()),
            NpgsqlFloor: Phase(Stage.Planned, static session => session.NpgsqlCommands()),
            Write: Phase(Stage.Added, static session => session.WriteAll()),
            Accept: Phase(Stage.Written, static session => session.Accept()),
            Flush: Phase(Stage.Added, static session => session.Flush()),
            Driver: FlushMeter.DriverBytes(count)
        );
    }

    /// <summary>Brings a fresh session to a stage, unmeasured, then measures one step.</summary>
    private static long BytesAllocatedBy(
        WriteShape shape,
        int count,
        bool modified,
        Stage stage,
        Action<PhasedSession> step
    )
    {
        using var session = new PhasedSession(shape.Prepare(count, modified));

        session.BringTo(stage);

        return FlushMeter.BytesAllocatedBy(() => step(session));
    }
}
