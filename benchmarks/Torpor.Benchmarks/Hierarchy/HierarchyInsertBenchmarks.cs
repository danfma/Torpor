using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// Inserts <see cref="Count"/> new rows, built before the invocation: the unit of work
/// (<c>Add</c> of each and one flush) and a stateless <c>InsertMultiple</c>. <c>Subtype</c> writes
/// cards only and <c>Mixed</c> as many cards as wires, both through the root's type, each next to
/// the flat rows with the same values.
/// </summary>
/// <remarks>
/// The writes are not of equal width: the flat entity binds every column of its table, and a subtype
/// leaves out the two columns of its sibling.
/// </remarks>
public class HierarchyInsertBenchmarks : HierarchyBenchmarks
{
    private const int Count = 1_000;
    private const string StatefulCards = "StatefulCards";
    private const string StatefulMixed = "StatefulMixed";
    private const string StatelessCards = "StatelessCards";
    private const string StatelessMixedRows = "StatelessMixed";

    private List<FlatPayment> _flatCards = [];
    private List<FlatPayment> _flatMixed = [];
    private List<Payment> _cards = [];
    private List<Payment> _mixed = [];

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatefulCards)]
    public Task FlatCards() => AddAndFlushAsync(_flatCards);

    [Benchmark]
    [BenchmarkCategory(StatefulCards)]
    public Task Subtype() => AddAndFlushAsync(_cards);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatefulMixed)]
    public Task FlatMixed() => AddAndFlushAsync(_flatMixed);

    [Benchmark]
    [BenchmarkCategory(StatefulMixed)]
    public Task Mixed() => AddAndFlushAsync(_mixed);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatelessCards)]
    public Task StatelessFlatCards() => InsertMultipleAsync(_flatCards);

    [Benchmark]
    [BenchmarkCategory(StatelessCards)]
    public Task StatelessSubtype() => InsertMultipleAsync(_cards);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatelessMixedRows)]
    public Task StatelessFlatMixed() => InsertMultipleAsync(_flatMixed);

    [Benchmark]
    [BenchmarkCategory(StatelessMixedRows)]
    public Task StatelessMixed() => InsertMultipleAsync(_mixed);

    /// <summary>Removes the last invocation's rows and builds new ones.</summary>
    [IterationSetup]
    public void BuildPayments()
    {
        Storage.DeleteInserted();
        _flatCards = NewPayments.FlatCards(Count);
        _flatMixed = NewPayments.FlatCardsAndWires(Count);
        _cards = NewPayments.Cards(Count);
        _mixed = NewPayments.CardsAndWires(Count);
    }

    /// <summary>
    /// Checks that each benchmark stores its rows, since an insert that stored nothing would still
    /// be measured.
    /// </summary>
    protected override async Task PrepareArgumentsAsync()
    {
        var inserts = new Func<Task>[]
        {
            FlatCards,
            Subtype,
            FlatMixed,
            Mixed,
            StatelessFlatCards,
            StatelessSubtype,
            StatelessFlatMixed,
            StatelessMixed,
        };

        foreach (var insert in inserts)
        {
            BuildPayments();
            await insert();

            EnsureCount(checked((int)Storage.CountInserted()), Count);
        }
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
