using System;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// What one flush of N entities allocates on the calling thread, phase by phase, over a scripted
/// driver (no database, no Docker). Bytes are exact and the same on every machine and at any load,
/// once the one-time costs (JIT, caches, statement text) have been paid by warm-up flushes.
/// </summary>
/// <remarks>
/// A phase is measured on a session of its own, so the phases do not borrow from one another. The
/// driver is the scripted one of this test project: its batch command and parameter collection are
/// measured on their own (<see cref="FlushAllocation.Driver"/>), because a real driver allocates
/// its own there.
/// </remarks>
internal static class WriteAllocationProbe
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

    /// <summary>Measures only the whole public flush; the smallest of several runs.</summary>
    /// <param name="shape">The kind of entity.</param>
    /// <param name="count">How many are flushed.</param>
    /// <param name="modified">Whether they are modified entities (updates) or new ones (inserts).</param>
    /// <returns>The bytes the flush allocated.</returns>
    public static long MeasureFlush(WriteShape shape, int count, bool modified)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            Measured(shape, count, modified, Stage.Added, static flush => flush.Flush());
        }

        var smallest = long.MaxValue;

        for (var repeat = 0; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(
                smallest,
                Measured(shape, count, modified, Stage.Added, static flush => flush.Flush())
            );
        }

        return smallest;
    }

    private static FlushAllocation RunEveryPhase(WriteShape shape, int count, bool modified)
    {
        return new FlushAllocation(
            Add: Measured(shape, count, modified, Stage.Empty, static flush => flush.AddAll()),
            Cascade: Measured(shape, count, modified, Stage.Added, static flush => flush.Cascade()),
            Plan: Measured(shape, count, modified, Stage.Cascaded, static flush => flush.Plan()),
            Bind: Measured(shape, count, modified, Stage.Planned, static flush => flush.Bind()),
            BindNpgsql: Measured(shape, count, modified, Stage.Planned, static flush =>
                flush.BindToNpgsql()
            ),
            NpgsqlFloor: Measured(shape, count, modified, Stage.Planned, static flush =>
                flush.NpgsqlCommands()
            ),
            Write: Measured(shape, count, modified, Stage.Added, static flush => flush.WriteAll()),
            Accept: Measured(shape, count, modified, Stage.Written, static flush => flush.Accept()),
            Flush: Measured(shape, count, modified, Stage.Added, static flush => flush.Flush()),
            Driver: Driver(count)
        );
    }

    /// <summary>Brings a fresh session to a stage, unmeasured, then measures one step.</summary>
    private static long Measured(
        WriteShape shape,
        int count,
        bool modified,
        Stage stage,
        Action<PreparedFlush> step
    )
    {
        var flush = shape.Prepare(count, modified);

        flush.BringTo(stage);

        var before = GC.GetAllocatedBytesForCurrentThread();

        step(flush);

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        flush.Dispose();

        return bytes;
    }

    /// <summary>What the scripted driver allocates for the batch commands of N writes: not Torpor's.</summary>
    private static long Driver(int count)
    {
        using var connection = new ScriptedDataSource(new ScriptedDriver()).CreateConnection();
        using var batch = connection.CreateBatch();

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var index = 0; index < count; index++)
        {
            var command = batch.CreateBatchCommand();

            command.CommandText = "WRITE";
            batch.BatchCommands.Add(command);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}

/// <summary>How far a session has gone through a flush, before the step the probe measures.</summary>
internal enum Stage
{
    /// <summary>Nothing added: the entities are built and waiting.</summary>
    Empty,

    /// <summary>The entities are added (or, for an update, loaded and changed).</summary>
    Added,

    /// <summary>The flush has begun and the collection cascade pass has run.</summary>
    Cascaded,

    /// <summary>Every pending write is found and kept in an array.</summary>
    Planned,

    /// <summary>The write step ran: the writes are sent and wait to be accepted.</summary>
    Written,
}

/// <summary>The bytes each phase of one flush allocated.</summary>
/// <param name="Add">Session.Add of every entity (tracking).</param>
/// <param name="Cascade">BeginFlush of every tracker and the collection cascade pass.</param>
/// <param name="Plan">The flush cursor finding every pending write (the dirty check of an update).</param>
/// <param name="Bind">PrepareWrite of every write into a parameter collection that stores nothing.</param>
/// <param name="BindNpgsql">PrepareWrite of every write into a real Npgsql batch command, through Torpor's binder.</param>
/// <param name="NpgsqlFloor">The Npgsql batch commands alone, for the same writes.</param>
/// <param name="Write">The session's write step as a whole: cascade, plan, bind, the batch and its execution.</param>
/// <param name="Accept">Settling every entry once the flush succeeded.</param>
/// <param name="Flush">The whole public Flush.</param>
/// <param name="Driver">The scripted driver's own batch commands for the same writes.</param>
internal readonly record struct FlushAllocation(
    long Add,
    long Cascade,
    long Plan,
    long Bind,
    long BindNpgsql,
    long NpgsqlFloor,
    long Write,
    long Accept,
    long Flush,
    long Driver
)
{
    /// <summary>The batch, its commands and the checks, execution aside: the write step minus the phases measured apart.</summary>
    public long Assembly => Write - Cascade - Plan - Bind - Driver;

    /// <summary>What the public Flush adds to the write step and the accept: the guards and the implicit transaction.</summary>
    public long Tail => Flush - Write - Accept;

    /// <summary>What binding into Npgsql allocates beyond Npgsql's own command objects: parameters, mostly.</summary>
    public long NpgsqlParameters => BindNpgsql - NpgsqlFloor;

    public static FlushAllocation Smaller(FlushAllocation left, FlushAllocation right) =>
        new(
            Math.Min(left.Add, right.Add),
            Math.Min(left.Cascade, right.Cascade),
            Math.Min(left.Plan, right.Plan),
            Math.Min(left.Bind, right.Bind),
            Math.Min(left.BindNpgsql, right.BindNpgsql),
            Math.Min(left.NpgsqlFloor, right.NpgsqlFloor),
            Math.Min(left.Write, right.Write),
            Math.Min(left.Accept, right.Accept),
            Math.Min(left.Flush, right.Flush),
            Math.Min(left.Driver, right.Driver)
        );
}
