using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.UnitOfWork;

/// <summary>
/// Flushes a session whose one tracked order is unchanged: the dirty check alone, with no command
/// and no connection. The end-to-end unchanged flush adds the load and its round trip.
/// </summary>
[MemoryDiagnoser]
public class CleanFlushBenchmarks : TrackedOrderBenchmarks
{
    [GlobalSetup(Target = nameof(TorporFlush))]
    public void SetUpTorpor() => OpenTorpor();

    [GlobalSetup(Target = nameof(EfCoreSaveChanges))]
    public void SetUpEfCore() => OpenEfCore();

    [GlobalSetup(Target = nameof(NHibernateFlush))]
    public void SetUpHibernate() => OpenHibernate();

    [Benchmark(Baseline = true)]
    public void TorporFlush() => Torpor.Flush();

    [Benchmark]
    public int EfCoreSaveChanges() => EfCore.SaveChanges();

    [Benchmark]
    public void NHibernateFlush() => Hibernate.Flush();
}
