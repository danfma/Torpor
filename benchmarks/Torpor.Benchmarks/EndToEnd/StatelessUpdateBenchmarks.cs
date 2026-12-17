using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Benchmarks;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Updates N stored orders (N = 1,000 and 10,000) whose notes changed, in one commit. Before the
/// invocation the orders are built, stored at version 0 and changed in memory; the unit of work (the
/// baseline) also loads them by id in a session, which is then flushed once. It is compared with a
/// stateless session (one <c>Update</c> per order in one transaction, and one <c>UpdateMultiple</c>)
/// and with NHibernate's stateless session (one transaction, with and without a batch size). The
/// loads are not measured: a stateless session reads nothing here. Every contender sends one
/// <c>UPDATE</c> per order that sets every updatable column and checks the version. NHibernate's
/// batch size appears to leave these versioned updates unbatched (the dry run's allocations are
/// those of the unbatched contender), unlike its inserts; both are kept. See
/// <see cref="StatelessWriteBenchmarks"/>.
/// </summary>
public class StatelessUpdateBenchmarks : StatelessWriteBenchmarks
{
    private Func<Task> _flush = () => Task.CompletedTask;

    [Benchmark(Baseline = true)]
    public Task Torpor() => _flush();

    [Benchmark]
    public Task TorporStatelessSingle() => Stores.TorporWrites.UpdateEachAsync(Orders);

    [Benchmark]
    public Task TorporStatelessMultiple() => Stores.TorporWrites.UpdateManyAsync(Orders);

    [Benchmark]
    public Task NHibernateStateless() => Stores.NHibernateWrites.UpdateAsync(Orders);

    [Benchmark]
    public Task NHibernateStatelessBatched() => Stores.NHibernateWrites.UpdateBatchedAsync(Orders);

    [IterationSetup(Target = nameof(Torpor))]
    public void LoadOrders()
    {
        StoreOrders();

        _flush = Stores.TorporWrites.LoadAndChangeAsync(Orders).GetAwaiter().GetResult();
    }

    [IterationSetup(
        Targets = [
            nameof(TorporStatelessSingle),
            nameof(TorporStatelessMultiple),
            nameof(NHibernateStateless),
            nameof(NHibernateStatelessBatched),
        ]
    )]
    public void ChangeOrders()
    {
        StoreOrders();

        foreach (var order in Orders)
        {
            order.Annotate(OrderNotes.Next(order.Notes));
        }
    }

    private void StoreOrders()
    {
        Orders = NewOrdersOf(Count);

        StoredOrders
            .InsertAsync(BenchmarkDatabase.ConnectionString, Orders)
            .GetAwaiter()
            .GetResult();
    }
}
