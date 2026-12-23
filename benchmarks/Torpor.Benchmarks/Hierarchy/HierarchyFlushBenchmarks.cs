using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// A flush of <see cref="PaymentStorage.RowCount"/> tracked entities: with nothing changed, and with
/// the amount of every one changed (the unit of work's update of many rows). The mixed flush holds
/// as many cards as wires. The flat session holds the flat card rows. A session stays open for the
/// whole run.
/// </summary>
/// <remarks>
/// Nothing vacuums between the dirty flushes. They change no indexed column, so PostgreSQL updates
/// the rows as heap-only tuples and prunes the old versions as it goes: after about 190,000 updated
/// rows, 99.9% of them heap-only, a table had grown from 24 kB to 48 kB, and no autovacuum had run.
/// Each benchmark runs in its own process over recreated tables, so none inherits it.
/// </remarks>
public class HierarchyFlushBenchmarks : HierarchyBenchmarks
{
    private const string Clean = nameof(Clean);
    private const string Dirty = nameof(Dirty);

    private ISession _flatSession = null!;
    private ISession _cardSession = null!;
    private ISession _mixedSession = null!;
    private IList<FlatPayment> _flat = [];
    private IList<CardPayment> _cards = [];
    private IList<Payment> _mixed = [];
    private int _operation;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Clean)]
    public void CleanFlat() => _flatSession.Flush();

    [Benchmark]
    [BenchmarkCategory(Clean)]
    public void CleanSubtype() => _cardSession.Flush();

    [Benchmark]
    [BenchmarkCategory(Clean)]
    public void CleanMixed() => _mixedSession.Flush();

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Dirty)]
    public Task DirtyFlat()
    {
        var amount = NextAmount();

        foreach (var payment in _flat)
        {
            payment.Amount = amount;
        }

        return _flatSession.FlushAsync().AsTask();
    }

    [Benchmark]
    [BenchmarkCategory(Dirty)]
    public Task DirtySubtype()
    {
        var amount = NextAmount();

        foreach (var payment in _cards)
        {
            payment.Amount = amount;
        }

        return _cardSession.FlushAsync().AsTask();
    }

    [Benchmark]
    [BenchmarkCategory(Dirty)]
    public Task DirtyMixed()
    {
        var amount = NextAmount();

        foreach (var payment in _mixed)
        {
            payment.Amount = amount;
        }

        return _mixedSession.FlushAsync().AsTask();
    }

    /// <summary>Loads each session's entities.</summary>
    protected override async Task PrepareArgumentsAsync()
    {
        _flatSession = Storage.Sessions.OpenSession();

        _flat = await _flatSession
            .Query<FlatPayment>()
            .Where(FlatPaymentColumns.Kind.Eq("card"))
            .ListAsync();

        _cardSession = Storage.Sessions.OpenSession();
        _cards = await _cardSession.Query<CardPayment>().ListAsync();
        _mixedSession = Storage.Sessions.OpenSession();

        // Both kinds: the first cards and the first wires by reference.
        _mixed = await _mixedSession
            .Query<Payment>()
            .OrderBy(PaymentColumns.Reference.Asc())
            .Take(PaymentStorage.RowCount)
            .ListAsync();

        PaymentStorage.Ensure(
            !_flatSession.IsDirty() && !_cardSession.IsDirty() && !_mixedSession.IsDirty(),
            "clean sessions"
        );

        PaymentStorage.EnsureCount(_flat.Count, PaymentStorage.RowCount);
        PaymentStorage.EnsureCount(_cards.Count, PaymentStorage.RowCount);

        PaymentStorage.EnsureCount(
            _mixed.OfType<WirePayment>().Count(),
            PaymentStorage.RowCount / 2
        );
    }

    /// <summary>Disposes the sessions.</summary>
    protected override void Release()
    {
        _flatSession.Dispose();
        _cardSession.Dispose();
        _mixedSession.Dispose();
    }

    private decimal NextAmount() => ++_operation;
}
