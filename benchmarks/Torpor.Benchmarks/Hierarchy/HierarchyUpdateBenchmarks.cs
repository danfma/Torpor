using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// A stateless <c>UpdateMultiple</c> of <see cref="PaymentStorage.RowCount"/> detached rows with a
/// new amount. The flat batch holds the flat card rows. The mixed batch holds as many cards as wires, one column-array statement per subtype.
/// The unit of work's update of many rows is <see cref="HierarchyFlushBenchmarks"/>.
/// </summary>
/// <remarks>
/// The writes are not of equal width: the flat entity updates every column of its table but the key,
/// and a subtype only its own and the root's, so a ratio below one does not say the hierarchy's
/// dispatch is free.
/// <para>Nothing vacuums between updates, for the reason <see cref="HierarchyFlushBenchmarks"/> gives.</para>
/// </remarks>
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
    protected override async Task PrepareArgumentsAsync()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        _flat =
        [
            .. await session
                .Query<FlatPayment>()
                .Where(FlatPaymentColumns.Kind.Eq("card"))
                .ListAsync(),
        ];

        _cards = [.. await session.Query<CardPayment>().ListAsync()];

        var wires = await session.Query<WirePayment>().ListAsync();

        _mixed =
        [
            .. _cards
                .Take(PaymentStorage.RowCount / 2)
                .Concat(wires.Take(PaymentStorage.RowCount / 2)),
        ];

        PaymentStorage.EnsureCount(_flat.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(_cards.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(_mixed.Count, PaymentStorage.RowCount);

        // An update that stored nothing would still be measured, so one is read back.
        await UpdateAsync(_mixed);

        var amount = _mixed[0].Amount;

        PaymentStorage.Ensure(
            (await session.GetAsync<Payment, Guid>(_mixed[0].Id))?.Amount == amount,
            "the update of a mixed batch to be stored"
        );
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
