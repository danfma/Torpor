using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// <see cref="LoadModifyFlushBenchmarks"/> for an entity with no version (benchmark note 0014; the
/// gate ADR-0010 asked for): loads one tag with tracking, changes its label and writes the change,
/// in a fresh session per operation. The write has no affected-rows check and no version parameter.
/// <c>HandWrittenNpgsql</c> is the control in the same run: one <c>SELECT</c> and one
/// <c>UPDATE</c>, no library.
/// </summary>
[MemoryDiagnoser]
public class UnversionedLoadModifyFlushBenchmarks : EndToEndBenchmarks
{
    private static readonly Guid Id = SeedTags.IdAt(SeedTags.WrittenRow);

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.TorporTags.RelabelAsync(Id);

    [Benchmark]
    public Task HandWrittenNpgsql() => Stores.HandWrittenTags.RelabelAsync(Id);

    [GlobalSetup(Target = nameof(HandWrittenNpgsql))]
    public void OpenHandWritten() => Open(stores => stores.OpenHandWrittenTags());
}
