using System;
using System.Threading.Tasks;
using Torpor.Allocations.Tests.Reads;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins that clean <c>Flush()</c> and <c>IsDirty()</c> on tracked entities with populated
/// <c>jsonb</c> documents allocate zero bytes after warmup (issue #97, ADR-0027): dirty checking
/// compares UTF-8 output written into a pooled per-thread writer against the captured
/// <c>JsonbSnapshot</c> bytes.
/// </summary>
[NotInParallel]
public sealed class JsonbFlushAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    private static readonly MemoWorld Memos = new();

    [Test]
    [Arguments(1)]
    [Arguments(100)]
    public async Task CleanFlushOfTrackedJsonbEntitiesAllocatesNothing(int count)
    {
        using var session = Memos.OpenSession(count);

        var loaded = session.Query<Memo>().List();

        await Assert.That(loaded.Count).IsEqualTo(count);

        var bytes = Smallest(() => FlushMeter.BytesAllocatedBy(session.Flush));

        await Assert.That(bytes).IsEqualTo(0);
    }

    [Test]
    [Arguments(1)]
    [Arguments(100)]
    public async Task IsDirtyOfTrackedJsonbEntitiesAllocatesNothing(int count)
    {
        using var session = Memos.OpenSession(count);

        var loaded = session.Query<Memo>().List();

        await Assert.That(loaded.Count).IsEqualTo(count);

        var (bytes, dirty) = SmallestDirty(() => FlushMeter.Measure(session.IsDirty));

        await Assert.That(dirty).IsFalse();
        await Assert.That(bytes).IsEqualTo(0);
    }

    [Test]
    public async Task IsDirtyDetectsInPlaceJsonbMutationWithoutAllocating()
    {
        using var session = Memos.OpenSession(1);

        var loaded = session.Query<Memo>().List();

        loaded[0].Layout.Title = "mutated title";

        var (bytes, dirty) = SmallestDirty(() => FlushMeter.Measure(session.IsDirty));

        await Assert.That(dirty).IsTrue();
        await Assert.That(bytes).IsEqualTo(0);
    }

    private static long Smallest(Func<long> run)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, run());
        }

        return smallest;
    }

    private static (long Bytes, bool Dirty) SmallestDirty(Func<(long Bytes, bool Dirty)> run)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            var next = run();

            if (next.Bytes < smallest.Bytes)
            {
                smallest = next;
            }
        }

        return smallest;
    }
}
