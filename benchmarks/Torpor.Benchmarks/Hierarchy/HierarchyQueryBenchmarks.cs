using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// <see cref="PaymentStorage.RowCount"/> rows of one criteria query, each hierarchy query next to the
/// flat one that returns the same rows from a table of the same size. <c>Root</c> and <c>Flat</c>
/// read without a predicate and get cards and wires alternately. <c>Subtype</c> and
/// <c>FlatCards</c> get cards only.
/// </summary>
/// <remarks>
/// A subtype query carries the discriminator predicate: with no index on the column, the server
/// reads past the wire rows, about twice the rows it returns. <c>FlatCards</c> filters on the same
/// column, so the ratio of <c>Subtype</c> to it leaves that cost out. <c>FlatCards</c> against
/// <c>Flat</c> shows it, together with building the criterion and reading other values.
/// </remarks>
public class HierarchyQueryBenchmarks : HierarchyBenchmarks
{
    private const string StatefulRootRows = "StatefulRoot";
    private const string StatefulSubtypeRows = "StatefulSubtype";
    private const string StatelessRootRows = "StatelessRoot";
    private const string StatelessSubtypeRows = "StatelessSubtype";

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatefulRootRows)]
    public async Task<IList<FlatPayment>> Flat()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<FlatPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(StatefulRootRows)]
    public async Task<IList<Payment>> Root()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<Payment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatefulSubtypeRows)]
    public async Task<IList<FlatPayment>> FlatCards()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session
            .Query<FlatPayment>()
            .Where(FlatPaymentColumns.Kind.Eq("card"))
            .Take(PaymentStorage.RowCount)
            .ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(StatefulSubtypeRows)]
    public async Task<IList<CardPayment>> Subtype()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.Query<CardPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatelessRootRows)]
    public async Task<IList<FlatPayment>> StatelessFlat()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<FlatPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(StatelessRootRows)]
    public async Task<IList<Payment>> StatelessRoot()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<Payment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(StatelessSubtypeRows)]
    public async Task<IList<FlatPayment>> StatelessFlatCards()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session
            .Query<FlatPayment>()
            .Where(FlatPaymentColumns.Kind.Eq("card"))
            .Take(PaymentStorage.RowCount)
            .ListAsync();
    }

    [Benchmark]
    [BenchmarkCategory(StatelessSubtypeRows)]
    public async Task<IList<CardPayment>> StatelessSubtype()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.Query<CardPayment>().Take(PaymentStorage.RowCount).ListAsync();
    }

    /// <summary>Checks that each query returns the rows its baseline or its case is compared by.</summary>
    protected override async Task PrepareArgumentsAsync()
    {
        var flat = await Flat();
        var root = await StatelessRoot();
        var flatCards = await FlatCards();
        var cards = await Subtype();

        PaymentStorage.EnsureCount(flat.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(root.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(flatCards.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(cards.Count, PaymentStorage.RowCount);

        PaymentStorage.EnsureCount(
            root.OfType<WirePayment>().Count(),
            flat.Count(static payment => payment.Kind == "wire")
        );

        PaymentStorage.Ensure(
            root.OfType<CardPayment>().Any() && root.OfType<WirePayment>().Any(),
            "rows of both subtypes from the root"
        );

        PaymentStorage.Ensure(
            flatCards.All(static payment => payment.Kind == "card"),
            "only card rows from the filtered flat query"
        );
    }
}
