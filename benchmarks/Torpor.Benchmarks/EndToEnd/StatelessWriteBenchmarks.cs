using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// What the stateless write benchmarks share (ADR-0033). The orders are built, and for an update
/// stored, before each invocation and the rows are deleted after it, outside the measurement, so
/// every contender starts every invocation from the same table and the same instances. The measured
/// work is the write of N orders the application holds: the unit of work (the baseline), a stateless
/// session writing one statement per order in one transaction, a stateless session in one multiple
/// call, and NHibernate's stateless session in one transaction with and without a batch size. The
/// host's <see cref="Contenders.StatelessVerification"/> proved that every contender writes the same
/// columns, checks the same version and commits once.
/// </summary>
/// <remarks>
/// One invocation per iteration: the prepared state is spent by the write (an inserted row exists, an
/// updated row has a new version), so BenchmarkDotNet's per-iteration hooks must run before each one.
/// </remarks>
[MemoryDiagnoser]
[InvocationCount(1, 1)]
public abstract class StatelessWriteBenchmarks : EndToEndBenchmarks
{
    [Params(1_000, 10_000)]
    public int Count { get; set; }

    protected IReadOnlyList<Order> Orders { get; set; } = [];

    [GlobalSetup(Targets = ["TorporStatelessSingle", "TorporStatelessMultiple"])]
    public void OpenTorporStateless() => Open(stores => stores.OpenTorpor());

    [GlobalSetup(Targets = ["NHibernateStateless", "NHibernateStatelessBatched"])]
    public void OpenNHibernateStateless() => Open(stores => stores.OpenNHibernateWrites());

    [IterationCleanup]
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "BenchmarkDotNet calls its iteration hooks on the benchmark instance."
    )]
    public void DeleteBenchmarkOrders() =>
        BenchmarkDatabase.DeleteInsertedOrders(BenchmarkDatabase.ConnectionString);

    /// <summary>Builds the orders of one invocation, with new identifiers and the version of a new order.</summary>
    protected static Order[] NewOrdersOf(int count) => Ordering.Benchmarks.NewOrders.Create(count);
}
