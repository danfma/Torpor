using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// <see cref="UpdateManyBenchmarks"/> for an entity with no version (benchmark note 0014; the gate
/// ADR-0010 asked for): loads N tags by id with tracking, changes the label of each and writes every
/// change with one flush, in a fresh session. The loads are the same work for every contender, so the
/// differences come from the flush: Torpor sends one atomic batch of N <c>UPDATE</c>s (no write is
/// checked, so no transaction), <see cref="TorporPerCommand"/> (the control in the same run) sends
/// <c>BEGIN</c>, N <c>UPDATE</c>s and <c>COMMIT</c>, and <c>HandWrittenNpgsql</c> sends N <c>SELECT</c>s
/// and N <c>UPDATE</c>s.
/// </summary>
[MemoryDiagnoser]
public class UnversionedUpdateManyBenchmarks : EndToEndBenchmarks
{
    private IReadOnlyList<Guid> _ids = [];

    [Params(10, 100)]
    public int Count { get; set; }

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.TorporTags.RelabelManyAsync(_ids);

    [Benchmark]
    public Task TorporPerCommand() => Stores.TorporPerCommandTags.RelabelManyAsync(_ids);

    [Benchmark]
    public Task HandWrittenNpgsql() => Stores.HandWrittenTags.RelabelManyAsync(_ids);

    [GlobalSetup(Target = nameof(HandWrittenNpgsql))]
    public void OpenHandWritten() => Open(stores => stores.OpenHandWrittenTags());

    protected override void PrepareArguments() =>
        _ids = SeedTags.IdsFrom(SeedTags.FirstFlushedRow, Count);
}
