using System;
using System.Buffers;

namespace Torpor.Sql;

/// <summary>
/// The map of a result whose columns Torpor matched by name: one reader ordinal per shape ordinal.
/// Only Torpor creates one (ADR-0006, Decision 8).
/// </summary>
/// <remarks>
/// <para>
/// <c>default(ColumnMap)</c> is invalid: it holds no ordinals, and reading through it throws.
/// Torpor never passes it, and generated code never creates one.
/// </para>
/// <para>
/// Two shape columns never share a reader ordinal, and the constructor rejects that on purpose.
/// Columns are matched by name, and one reader column has one name, so two distinct shape columns
/// cannot resolve to it. A map that says otherwise comes from a matching bug, so it fails at once
/// instead of hydrating one value into two members.
/// </para>
/// <para>
/// The constructor cannot check the ordinals against the shape's column count or the reader's
/// <c>FieldCount</c>: it sees neither. The resolver that builds a map (Phase 5) validates both, so a
/// map always has one entry per shape column and only ordinals the reader has.
/// </para>
/// </remarks>
public readonly struct ColumnMap : IColumnMap
{
    /// <summary>
    /// The highest reader ordinal whose repeats are found with a stack-allocated presence span;
    /// above it, a sorted pooled copy finds them, so a large ordinal never sizes an allocation.
    /// </summary>
    private const int HighestStackOrdinal = 255;

    private readonly int[] _readerOrdinals;

    /// <summary>
    /// Creates a map that takes ownership of <paramref name="readerOrdinals"/>: the map does not copy
    /// it, so the caller must neither keep nor change the array afterwards.
    /// </summary>
    /// <param name="readerOrdinals">
    /// The reader ordinal of each shape ordinal, indexed by shape ordinal: not empty, none negative,
    /// no two the same.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="readerOrdinals"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="readerOrdinals"/> is empty, or two shape ordinals share a reader ordinal.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A reader ordinal is negative.</exception>
    internal ColumnMap(int[] readerOrdinals)
    {
        ArgumentNullException.ThrowIfNull(readerOrdinals);

        if (readerOrdinals.Length == 0)
        {
            throw new ArgumentException(
                "A column map needs at least one column.",
                nameof(readerOrdinals)
            );
        }

        var highest = HighestOrdinal(readerOrdinals);

        if (highest <= HighestStackOrdinal)
        {
            RejectRepeatsWithPresence(readerOrdinals, highest);
        }
        else
        {
            RejectRepeatsBySorting(readerOrdinals);
        }

        _readerOrdinals = readerOrdinals;
    }

    /// <inheritdoc />
    public int this[int shapeOrdinal] => _readerOrdinals[shapeOrdinal];

    /// <summary>Finds the highest reader ordinal, rejecting a negative one.</summary>
    private static int HighestOrdinal(int[] readerOrdinals)
    {
        var highest = 0;

        foreach (var readerOrdinal in readerOrdinals)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(readerOrdinal, nameof(readerOrdinals));

            highest = Math.Max(highest, readerOrdinal);
        }

        return highest;
    }

    private static void RejectRepeatsWithPresence(int[] readerOrdinals, int highest)
    {
        Span<bool> seen = stackalloc bool[highest + 1];

        seen.Clear();

        foreach (var readerOrdinal in readerOrdinals)
        {
            if (seen[readerOrdinal])
            {
                throw MappedTwice(readerOrdinal, nameof(readerOrdinals));
            }

            seen[readerOrdinal] = true;
        }
    }

    private static void RejectRepeatsBySorting(int[] readerOrdinals)
    {
        var rented = ArrayPool<int>.Shared.Rent(readerOrdinals.Length);

        try
        {
            var sorted = rented.AsSpan(0, readerOrdinals.Length);

            readerOrdinals.CopyTo(sorted);
            sorted.Sort();

            for (var index = 1; index < sorted.Length; index++)
            {
                if (sorted[index] == sorted[index - 1])
                {
                    throw MappedTwice(sorted[index], nameof(readerOrdinals));
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rented);
        }
    }

    private static ArgumentException MappedTwice(int readerOrdinal, string parameterName) =>
        new(
            $"Reader ordinal {readerOrdinal} is mapped to more than one shape column.",
            parameterName
        );
}
