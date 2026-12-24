namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// The fixed pseudo-random order in which the mix chooses its filters: the same on every run and
/// build, so the cache of 64 holds the same texts.
/// </summary>
internal static class FilterSequence
{
    private const int Length = 1 << 14;

    public static int[] Create()
    {
        var masks = new int[Length];
        var state = 42u;

        for (var index = 0; index < masks.Length; index++)
        {
            // A linear congruential generator, whose high bits are the usable ones.
            state = unchecked((state * 1_664_525u) + 1_013_904_223u);
            masks[index] = (int)(state >> 25);
        }

        return masks;
    }
}
