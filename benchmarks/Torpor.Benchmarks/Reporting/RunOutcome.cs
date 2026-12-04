using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Toolchains.Results;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// The exit code of a benchmark run and the failures behind it. BenchmarkDotNet returns normally
/// when it measured nothing or only part of a benchmark: a benchmark it could not build or run
/// shows as NA, a launch that failed after an earlier one measured keeps the earlier results, and a
/// filter that matches nothing or arguments it rejects give no report at all. This turns all of
/// them into <see cref="Failed"/>, so a script can tell a failed run from a measured one.
/// </summary>
public sealed class RunOutcome
{
    /// <summary>Every selected benchmark was measured, or only information was requested.</summary>
    public const int Measured = 0;

    /// <summary>A benchmark failed, or nothing ran.</summary>
    public const int Failed = 3;

    private const string NothingRan =
        "nothing ran: no benchmark matched the filter, or BenchmarkDotNet rejected the arguments";

    private const string FilterOption = "--filter";

    // The argument lists BenchmarkDotNet 0.15.8 answers with information and no report, compared
    // case-insensitively like its parser: CommandLineParser 2.9.1's built-in --help and --version,
    // BenchmarkDotNet's --info, and its --list (Flat or Tree), which may also take a --filter.
    private static readonly string[][] StandaloneRequests =
    [
        ["--info"],
        ["--help"],
        ["--version"],
    ];

    private static readonly string[][] ListRequests =
    [
        ["--list", "flat"],
        ["--list", "tree"],
        ["--list=flat"],
        ["--list=tree"],
    ];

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

        await writer.WriteLineAsync("Torpor.Benchmarks: benchmarks without complete results:");

        foreach (var failure in _failures)
        {
            await writer.WriteLineAsync($"  {failure}");
        }
    }

    /// <summary>
    /// A benchmark fails when its report is not successful (BenchmarkDotNet 0.15.8 sets that when
    /// the build fails or a launch produces no workload result), when it has no result runs, or
    /// when one of its benchmark processes exited with a non-zero code, which BenchmarkDotNet does
    /// not check once the launch measured. Critical validation errors fail the run, and so does a
    /// run without reports, unless the arguments are an information request: one of <see cref="StandaloneRequests"/>, or
    /// one of <see cref="ListRequests"/> with an optional --filter and its patterns.
    /// </summary>
    public static RunOutcome Of(IReadOnlyList<string> args, IEnumerable<Summary> summaries)
    {
        var summaryList = summaries.ToList();
        var failures = summaryList.SelectMany(FailuresOf).ToList();
        var nothingRan = failures.Count == 0 && summaryList.All(summary => summary.Reports.IsEmpty);

        if (nothingRan && !RequestsInformation(args))
        {
            failures.Add(NothingRan);
        }

        return new RunOutcome(failures);
    }

    private static IEnumerable<string> FailuresOf(Summary summary)
    {
        var validationErrors = summary
            .ValidationErrors.Where(error => error.IsCritical)
            .Select(error => $"validation: {error.Message}");

        var failedBenchmarks = summary.Reports.Where(IsFailed).Select(Describe);

        return validationErrors.Concat(failedBenchmarks);
    }

    private static bool IsFailed(BenchmarkReport report) =>
        !report.Success
        || report.GetResultRuns().Count == 0
        || !report.ExecuteResults.All(ExitedCleanly);

    private static string Describe(BenchmarkReport report) =>
        report.GetResultRuns().Count == 0
            ? $"{report.BenchmarkCase.DisplayInfo} (NA)"
            : $"{report.BenchmarkCase.DisplayInfo} (a launch failed; the results are incomplete)";

    // No process means an in-process toolchain; a process without an exit code failed to exit.
    private static bool ExitedCleanly(ExecuteResult result) =>
        result.ProcessId is null || result.ExitCode == 0;

    private static bool RequestsInformation(IReadOnlyList<string> args) =>
        StandaloneRequests.Any(request => Matches(request, args))
        || ListRequests.Any(request => Matches(request, WithoutFilter(args)));

    private static bool Matches(string[] request, IReadOnlyList<string> args) =>
        request.SequenceEqual(args, StringComparer.OrdinalIgnoreCase);

    // Removes one --filter with its patterns; a --filter without patterns stays, so it never matches.
    private static List<string> WithoutFilter(IReadOnlyList<string> args)
    {
        var filterAt = args.ToList()
            .FindIndex(argument =>
                argument.Equals(FilterOption, StringComparison.OrdinalIgnoreCase)
            );

        var patterns =
            filterAt < 0
                ? 0
                : args.Skip(filterAt + 1).TakeWhile(argument => !argument.StartsWith('-')).Count();

        return patterns == 0
            ? args.ToList()
            : args.Take(filterAt).Concat(args.Skip(filterAt + 1 + patterns)).ToList();
    }
}
