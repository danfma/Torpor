using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>A flush of tracked entities with nothing changed.</summary>
public class HierarchyCleanFlushBenchmarks : HierarchyFlushBenchmarks
{
    private const string Cards = "CleanCards";
    private const string Mixed = "CleanMixed";

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Cards)]
    public void CleanFlatCards() => FlatCardSession.Flush();

    [Benchmark]
    [BenchmarkCategory(Cards)]
    public void CleanSubtype() => CardSession.Flush();

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Mixed)]
    public void CleanFlatMixed() => FlatMixedSession.Flush();

    [Benchmark]
    [BenchmarkCategory(Mixed)]
    public void CleanMixed() => MixedSession.Flush();
}
