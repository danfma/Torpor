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
/// <remarks>
/// Stateless loading saves per-row tracking memory compared to <see cref="Torpor"/>, yet
/// <see cref="TorporStatelessMultiple"/> still allocates more overall (~1.5x–1.6x in dry runs:
/// 2.83 MB vs 1.80 MB at N = 1,000; 28.79 MB vs 18.92 MB at N = 10,000) because the columns sent in
/// each <c>UPDATE</c> differ by API: with no snapshot, a stateless session sends all 8 updatable
/// columns plus 2 <c>WHERE</c> parameters (10 <c>NpgsqlParameter</c>s per command in one in-memory
/// <c>NpgsqlBatch</c>, exceeding <c>NpgsqlParameterCollection</c>'s initial capacity), whereas the
/// tracked flush sends only the 2 changed columns (<c>notes</c>, <c>version</c>) plus 2 <c>WHERE</c>
/// parameters (4 <c>NpgsqlParameter</c>s per command). Those extra 6 Npgsql parameters per row in
/// the write batch (2.42 MB / 24.68 MB for the batch alone in <see cref="StatelessUpdateBenchmarks"/>)
/// outweigh the tracking memory saved during load. See <see cref="StatelessWriteBenchmarks"/>.
/// </remarks>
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
