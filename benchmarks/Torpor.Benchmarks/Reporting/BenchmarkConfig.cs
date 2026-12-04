using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters.Json;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// BenchmarkDotNet's defaults (iteration counts included) plus the columns the report needs:
/// P50, P95 and P99 next to the mean, and the full JSON for the raw measurements.
/// </summary>
public static class BenchmarkConfig
{
    public static IConfig Create() =>
        DefaultConfig
            .Instance.AddColumn(StatisticColumn.P50, StatisticColumn.P95, new P99Column())
            .AddExporter(JsonExporter.Full);
}
