using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// Whether the arguments of a run select a benchmark of some classes, for what must happen only
/// before they run: no filter selects every benchmark, an information request (<c>--list</c>,
/// <c>--info</c>) runs none, and a filter selects those its glob patterns match (<c>*</c> and
/// <c>?</c>, case-insensitive, as BenchmarkDotNet's) in the full name of a benchmark, which this also
/// matches against the class's name and the class's full name. It errs on the side of selecting: a
/// check that runs when it need not costs time, one that is skipped leaves benchmarks unverified.
/// </summary>
public static class BenchmarkSelection
{
    private const string FilterOption = "--filter";
    private const string FilterShortOption = "-f";

    /// <summary>Whether a run with <paramref name="args"/> runs a benchmark of one of <paramref name="classes"/>.</summary>
    public static bool Includes(IReadOnlyList<string> args, params Type[] classes)
    {
        if (InformationRequest.Matches(args))
        {
            return false;
        }

        var patterns = PatternsOf(args);

        return patterns.Count == 0
            || classes
                .SelectMany(NamesOf)
                .Any(name => patterns.Any(pattern => Glob(pattern).IsMatch(name)));
    }

    private static List<string> PatternsOf(IReadOnlyList<string> args)
    {
        var patterns = new List<string>();

        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];

            if (argument.StartsWith(FilterOption + "=", StringComparison.OrdinalIgnoreCase))
            {
                patterns.Add(argument[(FilterOption.Length + 1)..]);
            }
            else if (
                argument.Equals(FilterOption, StringComparison.OrdinalIgnoreCase)
                || argument.Equals(FilterShortOption, StringComparison.OrdinalIgnoreCase)
            )
            {
                patterns.AddRange(args.Skip(index + 1).TakeWhile(next => !next.StartsWith('-')));
            }
        }

        return patterns;
    }

    private static IEnumerable<string> NamesOf(Type benchmarkClass) =>
        benchmarkClass
            .GetMethods()
            .Where(method => method.IsDefined(typeof(BenchmarkAttribute)))
            .SelectMany(method =>
                new[]
                {
                    $"{benchmarkClass.FullName}.{method.Name}",
                    $"{benchmarkClass.Name}.{method.Name}",
                    benchmarkClass.FullName!,
                    benchmarkClass.Name,
                }
            );

    private static Regex Glob(string pattern) =>
        new(
            "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        );
}
