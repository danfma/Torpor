using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// <see cref="PaymentStorage.RowCount"/> rows of one criteria query: a flat entity, the root of the
/// hierarchy (rows of both subtypes) and one subtype (the discriminator predicate).
/// </summary>
public class HierarchyQueryBenchmarks : HierarchyBenchmarks
{
    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateful)]
    public async Task<IList<FlatPayment>> Flat()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<FlatPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public async Task<IList<Payment>> Root()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<Payment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public async Task<IList<CardPayment>> Subtype()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<CardPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateless)]
    public async Task<IList<FlatPayment>> StatelessFlat()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<FlatPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public async Task<IList<Payment>> StatelessRoot()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<Payment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public async Task<IList<CardPayment>> StatelessSubtype()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<CardPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    /// <summary>Checks that every query reads as many rows as the others, the root's of both kinds.</summary>
    protected override void PrepareArguments()
    {
        using var session = Storage.Sessions.OpenSession();
        using var stateless = Storage.Sessions.OpenStatelessSession();

        var flat = session.Query<FlatPayment>().Take(PaymentStorage.RowCount).List();
        var cards = session.Query<CardPayment>().Take(PaymentStorage.RowCount).List();
        var root = stateless.Query<Payment>().Take(PaymentStorage.RowCount).List();

        PaymentStorage.EnsureCount(flat.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(cards.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(root.Count, PaymentStorage.RowCount);

        PaymentStorage.Ensure(
            root.OfType<CardPayment>().Any() && root.OfType<WirePayment>().Any(),
            "rows of both subtypes from the root"
        );
    }
}
