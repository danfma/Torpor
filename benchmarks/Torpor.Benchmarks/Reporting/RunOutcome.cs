using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Reports;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// The exit code of a benchmark run and the failures behind it. BenchmarkDotNet returns normally
/// when it measured nothing: a benchmark it could not build or run shows as NA, and a filter that
/// matches nothing or arguments it rejects give no summary at all. This turns both into
/// <see cref="Failed"/>, so a script can tell a failed run from a measured one.
/// </summary>
public sealed class RunOutcome
{
    /// <summary>Every selected benchmark was measured, or only information was requested.</summary>
    public const int Measured = 0;

    /// <summary>A benchmark has no measurements, or nothing ran.</summary>
    public const int Failed = 3;

    // BenchmarkDotNet 0.15.8 returns no summary for these by design: --info and --list are its own
    // options, --help and --version come from CommandLineParser 2.9.1's built-in help and version.
    private static readonly string[] InformationOptions =
    [
        "--help",
        "--version",
        "--info",
        "--list",
    ];

    private const string NothingRan =
        "nothing ran: no benchmark matched the filter, or BenchmarkDotNet rejected the arguments";

    private readonly IReadOnlyList<string> _failures;

    private RunOutcome(IReadOnlyList<string> failures) => _failures = failures;

    /// <summary><see cref="Measured"/> or <see cref="Failed"/>.</summary>
    public int ExitCode => _failures.Count == 0 ? Measured : Failed;

    /// <summary>Lists the failures, one per line; writes nothing for a measured run.</summary>
    public async Task WriteToAsync(TextWriter writer)
    {
        if (_failures.Count == 0)
        {
            return;
        }

        await writer.WriteLineAsync("Torpor.Benchmarks: benchmarks without results:");

        foreach (var failure in _failures)
        {
            await writer.WriteLineAsync($"  {failure}");
        }
    }

    /// <summary>
    /// A benchmark fails when its report has no result runs: that is the condition under which
    /// BenchmarkDotNet 0.15.8's MarkdownExporter lists it under "Benchmarks with issues". Critical
    /// validation errors fail the run too, and so do no summaries unless information was requested.
    /// </summary>
    public static RunOutcome Of(IReadOnlyList<string> args, IEnumerable<Summary> summaries)
    {
        var summaryList = summaries.ToList();

        var failures =
            summaryList.Count == 0
                ? FailuresWithoutSummaries(args)
                : summaryList.SelectMany(FailuresOf).ToList();

        return new RunOutcome(failures);
    }

    private static List<string> FailuresWithoutSummaries(IReadOnlyList<string> args) =>
        RequestsInformation(args) ? [] : [NothingRan];

    private static IEnumerable<string> FailuresOf(Summary summary)
    {
        var validationErrors = summary
            .ValidationErrors.Where(error => error.IsCritical)
            .Select(error => $"validation: {error.Message}");

        var unmeasured = summary
            .Reports.Where(report => report.GetResultRuns().Count == 0)
            .Select(report => $"{report.BenchmarkCase.DisplayInfo} (NA)");

        return validationErrors.Concat(unmeasured);
    }

    // CommandLineParser matches option names case-insensitively here and accepts --name=value.
    private static bool RequestsInformation(IReadOnlyList<string> args) =>
        args.Any(argument => InformationOptions.Any(option => IsOption(argument, option)));

    private static bool IsOption(string argument, string option) =>
        argument.Equals(option, StringComparison.OrdinalIgnoreCase)
        || argument.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase);
}
