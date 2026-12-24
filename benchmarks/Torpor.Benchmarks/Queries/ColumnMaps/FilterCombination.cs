using System;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>Which of the seven optional filters a query has: one bit each.</summary>
internal readonly record struct FilterCombination
{
    public const int Count = 128;

    private FilterCombination(int bits) => Bits = bits;

    public int Bits { get; }

    public static FilterCombination From(int bits)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bits);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(bits, Count);

        return new FilterCombination(bits);
    }

    public bool Has(int filter) => (Bits & (1 << filter)) != 0;

    public static implicit operator int(FilterCombination self) => self.Bits;
}
