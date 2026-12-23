using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// Inserts <see cref="Count"/> new rows, built before the invocation: the unit of work
/// (<c>Add</c> of each and one flush) and a stateless <c>InsertMultiple</c>. The mixed batch holds as
/// many cards as wires.
/// </summary>
/// <remarks>
/// The writes are not of equal width: the flat entity binds every column of its table, and a subtype
/// leaves out the two columns of its sibling, so a ratio below one does not say the hierarchy's
/// dispatch is free.
/// </remarks>
public class HierarchyInsertBenchmarks : HierarchyBenchmarks
{
    private const int Count = 1_000;

    private List<FlatPayment> _flat = [];
    private List<Payment> _cards = [];
    private List<Payment> _mixed = [];

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateful)]
    public Task Flat() => AddAndFlushAsync(_flat);

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public Task Subtype() => AddAndFlushAsync(_cards);

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public Task Mixed() => AddAndFlushAsync(_mixed);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateless)]
    public Task StatelessFlat() => InsertMultipleAsync(_flat);

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public Task StatelessSubtype() => InsertMultipleAsync(_cards);

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public Task StatelessMixed() => InsertMultipleAsync(_mixed);

    /// <summary>Removes the last invocation's rows and builds new ones.</summary>
    [IterationSetup]
    public void BuildPayments()
    {
        Storage.DeleteInserted();
        _flat = PaymentStorage.NewFlatPayments(Count);
        _cards = PaymentStorage.NewCards(Count);
        _mixed = PaymentStorage.NewCardsAndWires(Count);
    }

    private async Task AddAndFlushAsync<TEntity>(List<TEntity> payments)
        where TEntity : class
    {
        await using var session = Storage.Sessions.OpenSession();

        foreach (var payment in payments)
        {
            session.Add(payment);
        }

        await session.FlushAsync();
    }

    private async Task InsertMultipleAsync<TEntity>(List<TEntity> payments)
        where TEntity : class
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        await session.InsertMultipleAsync(payments);
    }
}
