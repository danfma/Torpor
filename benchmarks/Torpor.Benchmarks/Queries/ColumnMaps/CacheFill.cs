using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// The two states of the cache for the one measured text, both full: with the text among the
/// cached ones, or filled with other texts before the measured one ever ran.
/// </summary>
internal static class CacheFill
{
    /// <summary>The filters of the measured text: three of the seven.</summary>
    public static readonly FilterCombination MeasuredFilters = FilterCombination.From(0b010_1010);

    private const int Bound = ColumnMapCache<ColumnMap>.MaxEntries;

    public static Task WithMeasuredTextAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows
    ) => RunAsync(factory, shape, rows, Others(Bound - 1).Append(MeasuredFilters));

    public static Task WithoutMeasuredTextAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows
    ) => RunAsync(factory, shape, rows, Others(Bound));

    private static IEnumerable<FilterCombination> Others(int count) =>
        Enumerable
            .Range(0, FilterCombination.Count)
            .Select(FilterCombination.From)
            .Where(filters => filters != MeasuredFilters)
            .Take(count);

    private static async Task RunAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows,
        IEnumerable<FilterCombination> combinations
    )
    {
        foreach (var filters in combinations)
        {
            await shape.RunAsync(factory, filters, rows);
        }
    }
}
