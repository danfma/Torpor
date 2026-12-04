using System;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.UnitOfWork;

/// <summary>
/// A get by identifier that the identity map answers. For Torpor this is ADR-0004 prototype 8
/// through the public API: the generic virtual <c>ISession.Get</c>, the <c>EntitySlot</c> lookup of
/// the entity's tracker and the identity-map probe. A sealed session cannot be reached through the
/// public API, so the interface-versus-sealed comparison of Slice 3 is not repeated here.
/// </summary>
[MemoryDiagnoser]
public class IdentityMapHitBenchmarks : TrackedOrderBenchmarks
{
    [GlobalSetup(Targets = new[] { nameof(TorporGet), nameof(TorporGetAsync) })]
    public void SetUpTorpor() => OpenTorpor();

    [GlobalSetup(Target = nameof(EfCoreFind))]
    public void SetUpEfCore() => OpenEfCore();

    [GlobalSetup(Target = nameof(NHibernateGet))]
    public void SetUpHibernate() => OpenHibernate();

    [Benchmark(Baseline = true)]
    public Order? TorporGet() => Torpor.Get<Order, OrderId>(Id);

    /// <summary>A hit completes synchronously; anything else fails the benchmark.</summary>
    [Benchmark]
    public Order? TorporGetAsync()
    {
        var pending = Torpor.GetAsync<Order, OrderId>(Id);

        return pending.IsCompletedSuccessfully
            ? pending.Result
            : throw new InvalidOperationException(
                "An identity-map hit must complete synchronously."
            );
    }

    [Benchmark]
    public Order? EfCoreFind() => EfCore.Orders.Find(Id);

    [Benchmark]
    public Order? NHibernateGet() => Hibernate.Get<Order>(Id);
}
