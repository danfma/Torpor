using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Loads, annotates, and updates N stored orders (N = 1,000 and 10,000), measured whole for every
/// contender (ADR-0033): the unit of work (<see cref="Torpor"/> baseline, tracking every loaded
/// order and flushing once), a stateless session (<see cref="TorporStatelessSingle"/> and
/// <see cref="TorporStatelessMultiple"/>), and NHibernate's stateless session (with and without a
/// batch size). Unlike <see cref="StatelessUpdateBenchmarks"/>, session opening, query hydration,
/// tracking/snapshots (or their absence), mutation, and writing are all inside the measured call.
/// </summary>
public class StatelessUpdateLoadedBenchmarks : StatelessWriteBenchmarks
{
    private static readonly OrderNumber BatchNumber = OrderNumber.From(NewOrders.Number);

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.TorporWrites.LoadChangeAndFlushAsync(BatchNumber);

    [Benchmark]
    public Task TorporStatelessSingle() =>
        Stores.TorporWrites.LoadChangeAndUpdateEachAsync(BatchNumber);

    [Benchmark]
    public Task TorporStatelessMultiple() =>
        Stores.TorporWrites.LoadChangeAndUpdateManyAsync(BatchNumber);

    [Benchmark]
    public Task NHibernateStateless() =>
        Stores.NHibernateStateless.LoadChangeAndUpdateAsync(BatchNumber);

    [Benchmark]
    public Task NHibernateStatelessBatched() =>
        Stores.NHibernateStatelessBatched.LoadChangeAndUpdateAsync(BatchNumber);

    [IterationSetup]
    public void StoreOrders()
    {
        Orders = NewOrdersOf(Count);

        StoredOrders
            .InsertAsync(BenchmarkDatabase.ConnectionString, Orders)
            .GetAwaiter()
            .GetResult();
    }
}
