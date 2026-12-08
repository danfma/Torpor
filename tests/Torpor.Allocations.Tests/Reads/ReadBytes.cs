namespace Torpor.Allocations.Tests.Reads;

/// <summary>The bytes the calling thread allocated by one read, in the two windows it has.</summary>
/// <param name="Query">The call that lists or gets the owners (with their children, for a fetch).</param>
/// <param name="Loading">The collections' first use, which loads what the query did not.</param>
internal readonly record struct ReadBytes(long Query, long Loading)
{
    public long Total => Query + Loading;

    public static ReadBytes Smaller(ReadBytes left, ReadBytes right) =>
        left.Total <= right.Total ? left : right;
}
