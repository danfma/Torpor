using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Loads one order with tracking, changes its notes and writes the change, in a fresh session or
/// context per operation. The host verified that each library sends exactly one <c>UPDATE</c>.
/// Dapper loads, changes and runs a hand-written <c>UPDATE</c> of that column.
/// </summary>
[MemoryDiagnoser]
public class LoadModifyFlushBenchmarks : EndToEndBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.WrittenRow);

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.Torpor.AnnotateAsync(Id);

    [Benchmark]
    public Task EfCore() => Stores.EfCore.AnnotateAsync(Id);

    [Benchmark]
    public Task EfCoreCompiled() => Stores.EfCoreCompiled.AnnotateAsync(Id);

    [Benchmark]
    public Task Dapper() => Stores.Dapper.AnnotateAsync(Id);

    [Benchmark]
    public Task DapperAot() => Stores.DapperAot.AnnotateAsync(Id);

    [Benchmark]
    public Task NHibernate() => Stores.NHibernate.AnnotateAsync(Id);

    [GlobalSetup(Target = nameof(DapperInTransaction))]
    public void OpenDapperForControl() => Open(stores => stores.OpenDapper());

    /// <summary>
    /// Control experiment, not a library comparison: Dapper sending Torpor's statements (the
    /// <c>UPDATE</c> in an explicit transaction). If the implicit transaction explains Torpor's gap,
    /// this lands near <see cref="Torpor"/>.
    /// </summary>
    [Benchmark]
    public Task DapperInTransaction() => Stores.Dapper.AnnotateInTransactionAsync(Id);
}
