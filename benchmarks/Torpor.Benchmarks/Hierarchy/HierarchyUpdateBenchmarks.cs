using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// A stateless <c>UpdateMultiple</c> of <see cref="PaymentStorage.RowsPerKind"/> detached rows with
/// a new amount. <c>Subtype</c> writes cards only and <c>Mixed</c> as many cards as wires, one
/// column-array statement per subtype, both through the root's type, each next to the flat rows of
/// the same kinds. The unit of work's update of many rows is
/// <see cref="HierarchyDirtyFlushBenchmarks"/>.
/// </summary>
/// <remarks>
/// <para>
/// The writes are not of equal width: the flat entity updates every column of its table but the key,
/// and a subtype only its own and the root's.
/// </para>
/// <para>
/// Both tables are vacuumed as <see cref="HierarchyDirtyFlushBenchmarks"/> vacuums them, and for the
/// same reason.
/// </para>
/// </remarks>
[InvocationCount(32)]
public class HierarchyUpdateBenchmarks : HierarchyBenchmarks
{
    private const string Cards = "StatelessCards";
    private const string Mixed = "StatelessMixed";

    private List<FlatPayment> _flatCards = [];
    private List<FlatPayment> _flatMixed = [];
    private List<Payment> _cards = [];
    private List<Payment> _mixed = [];
    private int _operation;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Cards)]
    public Task StatelessFlatCards() => UpdateFlatAsync(_flatCards);

    [Benchmark]
    [BenchmarkCategory(Cards)]
    public Task StatelessSubtype() => UpdateAsync(_cards);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Mixed)]
    public Task StatelessFlatMixed() => UpdateFlatAsync(_flatMixed);

    [Benchmark]
    [BenchmarkCategory(Mixed)]
    public Task StatelessMixed() => UpdateAsync(_mixed);

    /// <summary>Removes the row versions the iteration's updates left behind.</summary>
    [IterationCleanup]
    public void Vacuum() => Storage.Vacuum();

    /// <summary>Reads the detached rows, whose versions each update advances.</summary>
    protected override async Task PrepareArgumentsAsync()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        var half = PaymentStorage.RowsPerKind / 2;

        var flat = await session.Query<FlatPayment>().ListAsync();
        var cards = await session.Query<CardPayment>().ListAsync();
        var wires = await session.Query<WirePayment>().ListAsync();

        _flatCards = [.. flat.Where(static payment => payment.Kind == PaymentKinds.Card)];

        _flatMixed =
        [
            .. _flatCards.Take(half),
            .. flat.Where(static payment => payment.Kind == PaymentKinds.Wire).Take(half),
        ];

        _cards = [.. cards];
        _mixed = [.. cards.Take(half), .. wires.Take(half)];

        EnsureCount(_flatCards.Count, PaymentStorage.RowsPerKind);
        EnsureCount(_flatMixed.Count, PaymentStorage.RowsPerKind);
        EnsureCount(_cards.Count, PaymentStorage.RowsPerKind);
        EnsureCount(_mixed.Count, PaymentStorage.RowsPerKind);

        // An update that stored nothing would still be measured, so rows are read back: a card of
        // each batch of cards, then a card and a wire of each mixed batch.
        await UpdateFlatAsync(_flatCards);
        await UpdateAsync(_cards);

        var flatCard = await session.GetAsync<FlatPayment, Guid>(_flatCards[0].Id);
        var card = await session.GetAsync<Payment, Guid>(_cards[0].Id);

        Ensure(
            flatCard?.Amount == _flatCards[0].Amount,
            "the update of the flat cards to be stored"
        );

        Ensure(card?.Amount == _cards[0].Amount, "the update of the cards to be stored");

        await UpdateFlatAsync(_flatMixed);
        await UpdateAsync(_mixed);

        foreach (var payment in new[] { _flatMixed[0], _flatMixed[^1] })
        {
            var stored = await session.GetAsync<FlatPayment, Guid>(payment.Id);

            Ensure(stored?.Amount == payment.Amount, "the update of the flat rows to be stored");
        }

        foreach (var payment in new[] { _mixed[0], _mixed[^1] })
        {
            var stored = await session.GetAsync<Payment, Guid>(payment.Id);

            Ensure(stored?.Amount == payment.Amount, "the update of a mixed batch to be stored");
        }

        Storage.Vacuum();
    }

    private async Task UpdateFlatAsync(List<FlatPayment> payments)
    {
        var amount = NextAmount();

        foreach (var payment in payments)
        {
            payment.Amount = amount;
        }

        await using var session = Storage.Sessions.OpenStatelessSession();

        await session.UpdateMultipleAsync(payments);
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
