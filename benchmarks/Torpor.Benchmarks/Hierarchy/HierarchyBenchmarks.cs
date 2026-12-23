using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// What the hierarchy benchmarks share: the seeded tables, one baseline per category (a flat entity
/// over a table of the same shape and with the same rows) and the allocations.
/// </summary>
/// <remarks>
/// <para>
/// The flat class holds the columns of both subtypes, so it is a wider object than either of them.
/// Its snapshot is about as wide as the hierarchy's, which holds the columns of both too. Part of a
/// difference comes from the object, and a ratio below one does not say the hierarchy's dispatch is
/// free.
/// </para>
/// <para>
/// The generator registers every mapping of this assembly in one <c>TorporMappings.AddTo</c>, so
/// the hierarchy's root, its two subtypes and the flat entity are also in the factories of the other
/// benchmarks that call it. Each array of a session with a slot per entity type is four references
/// (32 B) longer than without them. A session allocates one, and so does a stateless session that
/// only writes; a stateless session that reads allocates two.
/// </para>
/// </remarks>
[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public abstract class HierarchyBenchmarks
{
    /// <summary>The category of the benchmarks that use a session.</summary>
    protected const string Stateful = nameof(Stateful);

    /// <summary>The category of the benchmarks that use a stateless session.</summary>
    protected const string Stateless = nameof(Stateless);

    private protected PaymentStorage Storage { get; private set; } = null!;

    /// <summary>Recreates the tables, then prepares what the benchmarks pass.</summary>
    [GlobalSetup]
    public async Task Prepare()
    {
        Storage = PaymentStorage.Create();
        await PrepareArgumentsAsync();
    }

    /// <summary>Closes the data source.</summary>
    [GlobalCleanup]
    public void Close()
    {
        Release();
        Storage.Dispose();
    }

    /// <summary>Computes what the benchmarks pass, outside the measurement.</summary>
    protected virtual Task PrepareArgumentsAsync() => Task.CompletedTask;

    /// <summary>Disposes what <see cref="PrepareArgumentsAsync"/> opened, before the data source.</summary>
    protected virtual void Release() { }

    /// <summary>Fails a setup whose benchmark would not measure what it names.</summary>
    protected static void Ensure(bool holds, string expectation)
    {
        if (!holds)
        {
            throw new InvalidOperationException($"Expected {expectation}.");
        }
    }

    /// <summary>Fails a setup whose benchmark would measure fewer rows than it names.</summary>
    protected static void EnsureCount(int actual, int expected)
    {
        if (actual != expected)
        {
            throw new InvalidOperationException($"Expected {expected} rows, read {actual}.");
        }
    }
}
