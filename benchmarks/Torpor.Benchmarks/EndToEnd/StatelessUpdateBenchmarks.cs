using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Benchmarks;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Updates N stored orders (N = 1,000 and 10,000) whose notes changed, in one commit. Before the
/// invocation the orders are built, stored at version 0 and changed in memory. It compares a stateless
/// session (one <c>Update</c> per order in one transaction, and one <c>UpdateMultiple</c>) and
/// NHibernate's stateless session (one transaction, with and without a batch size, which batches its
/// versioned updates only with <c>adonet.batch_versioned_data</c>) with the unit of work. Every
/// contender sends one <c>UPDATE</c> per order and checks the version.
/// </summary>
/// <remarks>
/// <para>
/// The contenders do not send the same columns, as their APIs do not: a stateless session and
/// NHibernate have no snapshot, so each <c>UPDATE</c> sets all eight updatable columns, and the
/// tracked session sets the two that changed (notes and version).
/// </para>
/// <para>
/// The baseline is the flush alone. Its session is opened and its orders are loaded by id, and
/// changed, before the clock starts, as the instances of the others are built before it. So the
/// memory of tracking, the identity map and the snapshots, is not in its <c>Allocated</c> column, and
/// the <c>Alloc Ratio</c> of this class must not be read as a comparison of the unit of work with
/// a stateless session. Measuring the whole of load, change and write for every contender is in
/// <see cref="StatelessUpdateLoadedBenchmarks"/>.
/// </para>
/// See <see cref="StatelessWriteBenchmarks"/>.
/// </remarks>
public class StatelessUpdateBenchmarks : StatelessWriteBenchmarks
{
    private Func<Task> _flush = () => Task.CompletedTask;

    [Params(100, 1_000, 10_000)]
    public override int Count { get; set; }

    [Benchmark(Baseline = true)]
    public Task Torpor() => _flush();

    [Benchmark]
    public Task TorporStatelessSingle() => Stores.TorporWrites.UpdateEachAsync(Orders);

    [Benchmark]
    public Task TorporStatelessMultiple() => Stores.TorporWrites.UpdateManyAsync(Orders);

    [Benchmark]
    public Task TorporStatelessUnnest() => Stores.TorporWrites.UpdateUnnestAsync(Orders);

    [Benchmark]
    public Task NHibernateStateless() => Stores.NHibernateStateless.UpdateAsync(Orders);

    [Benchmark]
    public Task NHibernateStatelessBatched() =>
        Stores.NHibernateStatelessBatched.UpdateAsync(Orders);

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
            nameof(TorporStatelessUnnest),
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
