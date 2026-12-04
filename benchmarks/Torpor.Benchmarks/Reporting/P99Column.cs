using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using Perfolizer.Horology;
using Perfolizer.Metrology;
using Pragmastat.Metrology;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// The 99th percentile, which BenchmarkDotNet has no built-in column for. Like its P50 and P95, it is
/// a percentile of the iteration means, not of single operations.
/// </summary>
public sealed class P99Column : IColumn
{
    public string Id => "Torpor.P99";

    public string ColumnName => "P99";

    public bool AlwaysShow => true;

    public ColumnCategory Category => ColumnCategory.Statistics;

    public int PriorityInCategory => 3;

    public bool IsNumeric => true;

    public UnitType UnitType => UnitType.Time;

    public string Legend => "Percentile 99 of the iteration means";

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
    {
        var statistics = summary[benchmarkCase]?.ResultStatistics;

        if (statistics is null)
        {
            return "NA";
        }

        var interval = TimeInterval.FromNanoseconds(statistics.Percentiles.Percentile(99));

        return PerfolizerMeasurementFormatter.Instance.Format(
            interval.ToMeasurement(style.TimeUnit),
            "N2",
            style.CultureInfo,
            new UnitPresentation(style.PrintUnitsInContent, 0, true, false)
        );
    }

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;

    public bool IsAvailable(Summary summary) => true;
}
