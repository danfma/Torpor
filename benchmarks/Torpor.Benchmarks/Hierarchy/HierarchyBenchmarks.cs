using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// What the hierarchy benchmarks share: the seeded tables, one baseline per category (a flat entity
/// over a table of the same shape) and the allocations.
/// </summary>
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
    public void Prepare()
    {
        Storage = PaymentStorage.Create();
        PrepareArguments();
    }

    /// <summary>Closes the data source.</summary>
    [GlobalCleanup]
    public void Close()
    {
        Release();
        Storage.Dispose();
    }

    /// <summary>Computes what the benchmarks pass, outside the measurement.</summary>
    protected virtual void PrepareArguments() { }

    /// <summary>Disposes what <see cref="PrepareArguments"/> opened, before the data source.</summary>
    protected virtual void Release() { }
}
