using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// A stateless <c>UpdateMultiple</c> of <see cref="PaymentStorage.RowCount"/> detached rows with a
/// new amount. The mixed batch holds as many cards as wires, one column-array statement per subtype.
/// The unit of work's update of many rows is <see cref="HierarchyFlushBenchmarks"/>.
/// </summary>
public class HierarchyUpdateBenchmarks : HierarchyBenchmarks
{
    private List<FlatPayment> _flat = [];
    private List<Payment> _cards = [];
    private List<Payment> _mixed = [];
    private int _operation;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateless)]
    public async Task StatelessFlat()
    {
        var amount = NextAmount();

        foreach (var payment in _flat)
        {
            payment.Amount = amount;
        }

        await using var session = Storage.Sessions.OpenStatelessSession();

        await session.UpdateMultipleAsync(_flat);
    }

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public Task StatelessSubtype() => UpdateAsync(_cards);

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public Task StatelessMixed() => UpdateAsync(_mixed);

    /// <summary>Reads the detached rows, whose versions each update advances.</summary>
    protected override void PrepareArguments()
    {
        using var session = Storage.Sessions.OpenStatelessSession();

        _flat = [.. session.Query<FlatPayment>().List()];
        _cards = [.. session.Query<CardPayment>().List()];

        var wires = session.Query<WirePayment>().List();

        _mixed =
        [
            .. _cards
                .Take(PaymentStorage.RowCount / 2)
                .Concat(wires.Take(PaymentStorage.RowCount / 2)),
        ];

        PaymentStorage.EnsureCount(_flat.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(_cards.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(_mixed.Count, PaymentStorage.RowCount);
    }

    private async Task UpdateAsync(List<Payment> payments)
    {
        var amount = NextAmount();

        foreach (var payment in payments)
        {
            payment.Amount = amount;
        }

        await using var session = Storage.Sessions.OpenStatelessSession();

        await session.UpdateMultipleAsync(payments);
    }

    private decimal NextAmount() => ++_operation;
}
