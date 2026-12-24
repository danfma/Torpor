using System;
using System.Threading.Tasks;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Allocations.Tests;

/// <summary>
/// What adding and flushing N entities allocates on the calling thread, through the session's public
/// seams only (<c>Add</c>, <c>Flush</c>) over the scripted driver: the numbers the tests pin. Bytes
/// are exact and the same on any machine, once warm-up flushes have paid the one-time costs. The
/// query pins measure their steps with it too.
/// </summary>
internal static class FlushMeter
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    /// <summary>
    /// Measures, per entity, the bytes of tracking (<c>Add</c>) and Torpor's own bytes in the flush:
    /// the whole <c>Flush</c> minus what the scripted driver allocates for the same batch commands,
    /// which a real driver allocates for itself. Per entity is <c>(N=100 - N=10) / 90</c>.
    /// </summary>
    /// <param name="shape">The kind of entity.</param>
    /// <param name="modified">Whether the entities are modified (updates) or new (inserts).</param>
    /// <returns>The bytes per entity.</returns>
    public static (double Own, double Tracking) PerEntity(WriteShape shape, bool modified)
    {
        var few = Measure(shape, 10, modified);
        var many = Measure(shape, 100, modified);

        return ((many.Own - few.Own) / 90.0, (many.Tracking - few.Tracking) / 90.0);
    }

    private static (long Own, long Tracking) Measure(WriteShape shape, int count, bool modified)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            Once(shape, count, modified);
        }

        var smallest = Once(shape, count, modified);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            var next = Once(shape, count, modified);

            smallest = (
                Math.Min(smallest.Own, next.Own),
                Math.Min(smallest.Tracking, next.Tracking)
            );
        }

        return smallest;
    }

    private static (long Own, long Tracking) Once(WriteShape shape, int count, bool modified)
    {
        var driver = DriverBytes(count);

        using var prepared = shape.Prepare(count, modified);

        var tracking = BytesAllocatedBy(prepared.AddAll);
        var flush = BytesAllocatedBy(prepared.Flush);

        return (flush - driver, tracking);
    }

    /// <summary>What the scripted driver allocates for the batch commands of N writes: not Torpor's.</summary>
    public static long DriverBytes(int count)
    {
        using var connection = new ScriptedDataSource(new ScriptedDriver()).CreateConnection();
        using var batch = connection.CreateBatch();

        return BytesAllocatedBy(() =>
        {
            for (var index = 0; index < count; index++)
            {
                var command = batch.CreateBatchCommand();

                command.CommandText = "WRITE";
                batch.BatchCommands.Add(command);
            }
        });
    }

    /// <summary>Runs one step and returns the bytes the calling thread allocated meanwhile.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The bytes.</returns>
    public static long BytesAllocatedBy(Action step)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        step();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>The fewest bytes a step allocates once warmed up.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The bytes.</returns>
    public static long SmallestBytesAllocatedBy(Action step)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            BytesAllocatedBy(step);
        }

        var smallest = BytesAllocatedBy(step);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, BytesAllocatedBy(step));
        }

        return smallest;
    }

    /// <summary>
    /// The fewest bytes an asynchronous call allocates once warmed up. The call must complete before
    /// it returns: one that suspends goes on in another thread, whose bytes this thread's count
    /// misses, and races that thread for the state machines of its callers, so the count varies.
    /// </summary>
    /// <typeparam name="TResult">The result of <paramref name="call"/>.</typeparam>
    /// <param name="call">The call, over a driver that answers at once.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="InvalidOperationException">The call did not complete before returning.</exception>
    public static long SmallestBytesAllocatedByACompletedCall<TResult>(
        Func<ValueTask<TResult>> call
    ) =>
        SmallestBytesAllocatedBy(() =>
        {
            var pending = call();

            if (!pending.IsCompletedSuccessfully)
            {
                throw new InvalidOperationException("The measured call did not complete at once.");
            }

            _ = pending.Result;
        });

    /// <summary>Runs one step and returns both the bytes the calling thread allocated and its result.</summary>
    /// <typeparam name="TResult">The result of <paramref name="step"/>.</typeparam>
    /// <param name="step">The step.</param>
    /// <returns>The bytes allocated and the result.</returns>
    public static (long Bytes, TResult Result) Measure<TResult>(Func<TResult> step)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = step();

        return (GC.GetAllocatedBytesForCurrentThread() - before, result);
    }
}
