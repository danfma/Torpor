using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Loads N orders by id with tracking (N single-row reads, as Torpor has no query API yet), changes
/// the notes of each and writes every change with one flush, in a fresh session or context. The
/// loads are the same work for every contender, so the differences come from the flush: Torpor
/// sends one atomic batch of N <c>UPDATE</c>s, <see cref="TorporPerCommand"/> (the control in the
/// same run) sends <c>BEGIN</c>, N <c>UPDATE</c>s and <c>COMMIT</c>, and EF Core compiled batches.
/// The host verified with <see cref="UpdateAudit"/> that each sends exactly N <c>UPDATE</c>s.
/// </summary>
[MemoryDiagnoser]
public class UpdateManyBenchmarks : EndToEndBenchmarks
{
    private IReadOnlyList<OrderId> _ids = [];

    [Params(10, 100)]
    public int Count { get; set; }

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.Torpor.AnnotateManyAsync(_ids);

    [Benchmark]
    public Task TorporPerCommand() => Stores.TorporPerCommand.AnnotateManyAsync(_ids);

    [Benchmark]
    public Task EfCoreCompiled() => Stores.EfCoreCompiled.AnnotateManyAsync(_ids);

    protected override void PrepareArguments() =>
        _ids = SeedOrders.IdsFrom(SeedOrders.FirstFlushedRow, Count);
}
