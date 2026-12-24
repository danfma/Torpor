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
    public const int MeasuredMask = 0b010_1010;

    private const int Bound = ColumnMapCache<ColumnMap>.MaxEntries;

    public static Task WithMeasuredTextAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows
    ) => RunAsync(factory, shape, rows, OtherMasks(Bound - 1).Append(MeasuredMask));

    public static Task WithoutMeasuredTextAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows
    ) => RunAsync(factory, shape, rows, OtherMasks(Bound));

    private static IEnumerable<int> OtherMasks(int count) =>
        Enumerable
            .Range(0, OptionalFilters.Combinations)
            .Where(mask => mask != MeasuredMask)
            .Take(count);

    private static async Task RunAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows,
        IEnumerable<int> masks
    )
    {
        foreach (var mask in masks)
        {
            await shape.RunAsync(factory, mask, rows);
        }
    }
}
