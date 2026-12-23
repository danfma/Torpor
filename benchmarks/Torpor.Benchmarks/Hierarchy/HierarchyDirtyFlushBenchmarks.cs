using System;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// A flush of tracked entities with the amount of every one changed: the unit of work's update of
/// many rows.
/// </summary>
/// <remarks>
/// Both tables are vacuumed after every iteration, outside the measurement, and autovacuum is off on
/// them, so updated rows do not pile up and neither side is vacuumed while it is measured. That
/// needs a fixed invocation count per iteration, since BenchmarkDotNet would otherwise run one.
/// </remarks>
[InvocationCount(32)]
public class HierarchyDirtyFlushBenchmarks : HierarchyFlushBenchmarks
{
    private const string Cards = "DirtyCards";
    private const string Mixed = "DirtyMixed";

    private int _operation;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Cards)]
    public Task DirtyFlatCards()
    {
        var amount = NextAmount();

        foreach (var payment in FlatCardRows)
        {
            payment.Amount = amount;
        }

        return FlatCardSession.FlushAsync().AsTask();
    }

    [Benchmark]
    [BenchmarkCategory(Cards)]
    public Task DirtySubtype()
    {
        var amount = NextAmount();

        foreach (var payment in CardRows)
        {
            payment.Amount = amount;
        }

        return CardSession.FlushAsync().AsTask();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Mixed)]
    public Task DirtyFlatMixed()
    {
        var amount = NextAmount();

        foreach (var payment in FlatMixedRows)
        {
            payment.Amount = amount;
        }

        return FlatMixedSession.FlushAsync().AsTask();
    }

    [Benchmark]
    [BenchmarkCategory(Mixed)]
    public Task DirtyMixed()
    {
        var amount = NextAmount();

        foreach (var payment in MixedRows)
        {
            payment.Amount = amount;
        }

        return MixedSession.FlushAsync().AsTask();
    }

    /// <summary>Removes the row versions the iteration's updates left behind.</summary>
    [IterationCleanup]
    public void Vacuum() => Storage.Vacuum();

    /// <summary>
    /// Loads the entities and checks that each benchmark stores its change, since a flush that
    /// stored nothing would still be measured. The sessions share rows, so each check starts from
    /// newly loaded ones.
    /// </summary>
    protected override async Task PrepareArgumentsAsync()
    {
        await base.PrepareArgumentsAsync();

        await EnsureStoredAsync<FlatPayment>(
            DirtyFlatCards,
            () => [FlatCardRows[0].Id],
            static payment => payment.Amount
        );

        await EnsureStoredAsync<Payment>(
            DirtySubtype,
            () => [CardRows[0].Id],
            static payment => payment.Amount
        );

        await EnsureStoredAsync<FlatPayment>(
            DirtyFlatMixed,
            () =>
                [
                    FlatMixedRows.First(static payment => payment.Kind == PaymentKinds.Card).Id,
                    FlatMixedRows.First(static payment => payment.Kind == PaymentKinds.Wire).Id,
                ],
            static payment => payment.Amount
        );

        await EnsureStoredAsync<Payment>(
            DirtyMixed,
            () =>
                [
                    MixedRows.OfType<CardPayment>().First().Id,
                    MixedRows.OfType<WirePayment>().First().Id,
                ],
            static payment => payment.Amount
        );

        Storage.Vacuum();
    }

    private async Task EnsureStoredAsync<TPayment>(
        Func<Task> flush,
        Func<Guid[]> changedIds,
        Func<TPayment, decimal> amountOf
    )
        where TPayment : class
    {
        var ids = changedIds();

        await flush();

        await using (var session = Storage.Sessions.OpenStatelessSession())
        {
            foreach (var id in ids)
            {
                var stored = await session.GetAsync<TPayment, Guid>(id);

                Ensure(
                    stored is not null && amountOf(stored) == _operation,
                    "the change of a flush to be stored"
                );
            }
        }

        Release();
        await base.PrepareArgumentsAsync();
    }

    private decimal NextAmount() => ++_operation;
}
