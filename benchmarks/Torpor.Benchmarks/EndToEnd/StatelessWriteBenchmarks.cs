using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// What the stateless write benchmarks share (ADR-0033). The orders are built, and for an update
/// stored, before each invocation; the rows are deleted and the table vacuumed after it, outside the
/// measurement, so every contender starts every invocation from the same table (no dead rows left by
/// the one before) and the same instances. The measured work is either writing N orders the
/// application holds (<see cref="StatelessInsertBenchmarks"/>,
/// <see cref="StatelessUpdateBenchmarks"/>) or loading, changing, and updating them whole
/// (<see cref="StatelessUpdateLoadedBenchmarks"/>): the unit of work (the baseline), a stateless
/// session writing one statement per order in one transaction, a stateless session in one multiple
/// call, and NHibernate's stateless session in one transaction with and without a batch size. Every
/// contender sends one statement per row and commits once, and checks the version of an update; the
/// host's <see cref="Contenders.StatelessWriteVerification"/> proved it. What they write per row is
/// not identical, because the APIs differ: a stateless session and NHibernate write every updatable
/// column, the tracked <c>ISession</c> only the columns that changed.
/// </summary>
/// <remarks>
/// One invocation per iteration: the prepared state is spent by the write (an inserted row exists, an
/// updated row has a new version), so BenchmarkDotNet's per-iteration hooks must run before each one.
/// </remarks>
[MemoryDiagnoser]
[InvocationCount(1, 1)]
public abstract class StatelessWriteBenchmarks : EndToEndBenchmarks
{
    public virtual int Count { get; set; }

    protected IReadOnlyList<Order> Orders { get; set; } = [];

    [GlobalSetup(
        Targets = ["TorporStatelessSingle", "TorporStatelessMultiple", "TorporStatelessUnnest"]
    )]
    public void OpenTorporStateless() => Open(stores => stores.OpenTorpor());

    [GlobalSetup(Target = "NHibernateStateless")]
    public void OpenNHibernateStateless() => Open(stores => stores.OpenNHibernateStateless());

    [GlobalSetup(Target = "NHibernateStatelessBatched")]
    public void OpenNHibernateStatelessBatched() =>
        Open(stores => stores.OpenNHibernateStatelessBatched());

    [IterationCleanup]
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "BenchmarkDotNet calls its iteration hooks on the benchmark instance."
    )]
    public void DeleteBenchmarkOrders()
    {
        BenchmarkDatabase.DeleteInsertedOrders(BenchmarkDatabase.ConnectionString);
        BenchmarkDatabase.VacuumOrders(BenchmarkDatabase.ConnectionString);
    }

    /// <summary>The benchmark classes of <paramref name="assembly"/> that derive from this one.</summary>
    /// <param name="assembly">The benchmark assembly.</param>
    /// <returns>The classes, which the host's check of these benchmarks runs for.</returns>
    public static IEnumerable<Type> ClassesOf(Assembly assembly) =>
        assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(StatelessWriteBenchmarks)));

    /// <summary>Builds the orders of one invocation, with new identifiers and the version of a new order.</summary>
    protected static Order[] NewOrdersOf(int count) => Ordering.Benchmarks.NewOrders.Create(count);
}
