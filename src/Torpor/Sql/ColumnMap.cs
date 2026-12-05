using System;
using System.Collections.Generic;

namespace Torpor.Sql;

/// <summary>
/// The map of a result whose columns Torpor matched by name: one reader ordinal per shape ordinal.
/// Only Torpor creates one (ADR-0006, Decision 8).
/// </summary>
/// <remarks>
/// <c>default(ColumnMap)</c> is invalid: it holds no ordinals, and reading through it throws.
/// Torpor never passes it, and generated code never creates one.
/// </remarks>
public readonly struct ColumnMap : IColumnMap
{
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

        var seen = new HashSet<int>();

        foreach (var readerOrdinal in readerOrdinals)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(readerOrdinal, nameof(readerOrdinals));

            if (!seen.Add(readerOrdinal))
            {
                throw new ArgumentException(
                    $"Reader ordinal {readerOrdinal} is mapped to more than one shape column.",
                    nameof(readerOrdinals)
                );
            }
        }

        _readerOrdinals = readerOrdinals;
    }

    /// <inheritdoc />
    public int this[int shapeOrdinal] => _readerOrdinals[shapeOrdinal];
}
