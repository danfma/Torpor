using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Inserts N new orders (N = 1,000 and 10,000), built before the invocation, in one commit: the unit
/// of work (<c>Add</c> of every order and one flush, one atomic batch) against a stateless session
/// (one <c>Insert</c> per order in one transaction, and one <c>InsertMultiple</c>) and NHibernate's
/// stateless session (one transaction, with and without a batch size). See
/// <see cref="StatelessWriteBenchmarks"/>.
/// </summary>
public class StatelessInsertBenchmarks : StatelessWriteBenchmarks
{
    [Params(1_000, 10_000)]
    public override int Count { get; set; }

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.TorporWrites.AddAndFlushAsync(Orders);

    [Benchmark]
    public Task TorporStatelessSingle() => Stores.TorporWrites.InsertEachAsync(Orders);

    [Benchmark]
    public Task TorporStatelessMultiple() => Stores.TorporWrites.InsertManyAsync(Orders);

    [Benchmark]
    public Task NHibernateStateless() => Stores.NHibernateStateless.InsertAsync(Orders);

    [Benchmark]
    public Task NHibernateStatelessBatched() =>
        Stores.NHibernateStatelessBatched.InsertAsync(Orders);

    [IterationSetup]
    public void BuildOrders() => Orders = NewOrdersOf(Count);
}
