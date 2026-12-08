using System;

namespace Torpor.Allocations.Tests;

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
