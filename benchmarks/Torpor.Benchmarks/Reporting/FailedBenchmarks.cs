using System.Collections.Generic;
using System.Linq;
using BenchmarkDotNet.Reports;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// The benchmarks of a run that produced no measurements. BenchmarkDotNet shows them as NA and
/// lists them under "Benchmarks with issues" (a build that failed, a benchmark process that
/// crashed), yet returns normally; the host turns them into <see cref="ExitCode"/> so a script can
/// tell a failed run from a measured one.
/// </summary>
public sealed class FailedBenchmarks
{
    /// <summary>The process exit code of a run with failed benchmarks.</summary>
    public const int ExitCode = 3;

    private FailedBenchmarks(IReadOnlyList<string> descriptions) => Descriptions = descriptions;

    /// <summary>One line per failed benchmark or critical validation error.</summary>
    public IReadOnlyList<string> Descriptions { get; }

    public bool Any => Descriptions.Count > 0;

    /// <summary>
    /// Uses BenchmarkDotNet's own test for "Benchmarks with issues" (a report without result runs),
    /// plus the critical validation errors that stop a run before it measures anything.
    /// </summary>
    public static FailedBenchmarks In(IEnumerable<Summary> summaries)
    {
        var descriptions = summaries.SelectMany(DescriptionsOf).ToList();

        return new FailedBenchmarks(descriptions);
    }

    private static IEnumerable<string> DescriptionsOf(Summary summary)
    {
        var validationErrors = summary
            .ValidationErrors.Where(error => error.IsCritical)
            .Select(error => $"validation: {error.Message}");

        var unmeasured = summary
            .Reports.Where(report => report.GetResultRuns().Count == 0)
            .Select(report => report.BenchmarkCase.DisplayInfo);

        return validationErrors.Concat(unmeasured);
    }
}
