using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// What the hierarchy benchmarks share: the seeded tables, one baseline per category (a flat entity
/// over a table of the same shape and with the same rows) and the allocations.
/// </summary>
/// <remarks>
/// The generator registers every mapping of this assembly in one <c>TorporMappings.AddTo</c>, so
/// the hierarchy's root, its two subtypes and the flat entity are also in the factories of the other
/// benchmarks that call it. Each such session allocates an array with a slot per entity type, four
/// references (32 B) longer than without them: compare their allocations with that in mind.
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
}
