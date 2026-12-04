using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// The argument lists BenchmarkDotNet 0.15.8 answers with information and no report, compared
/// case-insensitively like its parser: CommandLineParser 2.9.1's built-in <c>--help</c> and
/// <c>--version</c> and BenchmarkDotNet's <c>--info</c>, each alone; or its <c>--list</c> with Flat
/// or Tree, optionally narrowed by one filter (<c>--filter</c> or <c>-f</c> with its patterns, or
/// <c>--filter=pattern</c>). Anything else is not an information request.
/// </summary>
public static class InformationRequest
{
    private const string FilterOption = "--filter";
    private const string FilterShortOption = "-f";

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

    /// <summary>Whether the whole argument list is an information request.</summary>
    public static bool Matches(IReadOnlyList<string> args) =>
        StandaloneRequests.Any(request => SameArguments(request, args))
        || ListRequests.Any(request => SameArguments(request, WithoutFilter(args)));

    private static bool SameArguments(string[] request, IReadOnlyList<string> args) =>
        request.SequenceEqual(args, StringComparer.OrdinalIgnoreCase);

    // Removes the first filter with its patterns; a filter without patterns stays, so it never matches.
    private static List<string> WithoutFilter(IReadOnlyList<string> args)
    {
        var arguments = args.ToList();
        var filterAt = arguments.FindIndex(IsFilter);

        var length = filterAt < 0 ? 0 : FilterLength(arguments, filterAt);

        if (length > 0)
        {
            arguments.RemoveRange(filterAt, length);
        }

        return arguments;
    }

    private static bool IsFilter(string argument) =>
        TakesPatterns(argument)
        || argument.StartsWith(FilterOption + "=", StringComparison.OrdinalIgnoreCase);

    private static bool TakesPatterns(string argument) =>
        IsOption(argument, FilterOption) || IsOption(argument, FilterShortOption);

    // --filter=pattern is one argument; --filter and -f take the patterns that follow, at least one.
    private static int FilterLength(List<string> arguments, int filterAt)
    {
        if (!TakesPatterns(arguments[filterAt]))
        {
            return arguments[filterAt].Length > FilterOption.Length + 1 ? 1 : 0;
        }

        var patterns = arguments
            .Skip(filterAt + 1)
            .TakeWhile(argument => !argument.StartsWith('-'))
            .Count();

        return patterns == 0 ? 0 : patterns + 1;
    }

    private static bool IsOption(string argument, string option) =>
        argument.Equals(option, StringComparison.OrdinalIgnoreCase);
}
