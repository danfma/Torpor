using System;
using System.Collections.Generic;
using System.Linq;
using BenchmarkDotNet.ConsoleArguments;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;

namespace Torpor.Benchmarks.Reporting;

/// <summary>
/// Whether a run selects a benchmark of some classes, for what must happen only before they run:
/// the arguments are parsed by BenchmarkDotNet's own parser and its filters are applied to the
/// benchmark cases of those classes, so every form it accepts (a glob on the name, on the
/// parameters, a category, an attribute) selects what it selects when the run starts. An information
/// request (<c>--list</c>, <c>--info</c>) runs none. When the arguments cannot be parsed, or the
/// cases cannot be built, the answer is yes: a check that runs when it need not costs time, one that
/// is skipped leaves benchmarks unverified.
/// </summary>
public static class BenchmarkSelection
{
    /// <summary>Whether a run with <paramref name="args"/> runs a benchmark of one of <paramref name="classes"/>.</summary>
    /// <param name="args">The arguments of the host.</param>
    /// <param name="classes">The benchmark classes.</param>
    /// <returns><see langword="true"/> when one runs, or when that cannot be told.</returns>
    public static bool Includes(IReadOnlyList<string> args, IEnumerable<Type> classes)
    {
        if (InformationRequest.Matches(args))
        {
            return false;
        }

        try
        {
            var (isSuccess, config, _) = ConfigParser.Parse([.. args], NullLogger.Instance);

            if (!isSuccess || config is null)
            {
                return true;
            }

            var filters = config.GetFilters().ToList();

            return classes
                .SelectMany(type =>
                    BenchmarkConverter.TypeToBenchmarks(type, config).BenchmarksCases
                )
                .Any(benchmark => filters.All(filter => filter.Predicate(benchmark)));
        }
        catch (Exception)
        {
            return true;
        }
    }
}
