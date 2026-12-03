using System;
using System.Numerics;

namespace Torpor.Sql;

/// <summary>
/// An immutable set of column ordinals. The first 64 live in one inline <see cref="ulong"/>, so the
/// common case never allocates; ordinals above 63 spill into an overflow array.
/// </summary>
/// <remarks>
/// It is a value-equality key, so it can index a cache of statements per set of changed columns.
/// <see cref="With"/> allocates only when it must grow or copy the overflow array.
/// </remarks>
public readonly struct ColumnSet : IEquatable<ColumnSet>
{
    /// <summary>
    /// The number of ordinals a set can hold: ordinals run from 0 to 4095. It bounds the overflow
    /// array (63 words), so a corrupt ordinal cannot allocate gigabytes; it is above the column
    /// limit of PostgreSQL (1600) and of SQL Server non-wide tables (1024).
    /// </summary>
    public const int MaxColumns = 4096;

    private const int WordBits = 64;

    private readonly ulong _inline;
    private readonly ulong[]? _overflow;

    private ColumnSet(ulong inline, ulong[]? overflow)
    {
        _inline = inline;
        _overflow = overflow;
    }

    /// <summary>Gets a value indicating whether the set has no ordinals.</summary>
    public bool IsEmpty
    {
        get
        {
            if (_inline != 0)
            {
                return false;
            }

            if (_overflow is null)
            {
                return true;
            }

            foreach (var word in _overflow)
            {
                if (word != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Gets the number of ordinals in the set.</summary>
    public int Count
    {
        get
        {
            var count = BitOperations.PopCount(_inline);

            if (_overflow is null)
            {
                return count;
            }

            foreach (var word in _overflow)
            {
                count += BitOperations.PopCount(word);
            }

            return count;
        }
    }

    private int WordCount => _overflow is null ? 1 : _overflow.Length + 1;

    /// <summary>Returns a set that also contains <paramref name="ordinal"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal, below <see cref="MaxColumns"/>.</param>
    /// <returns>The new set; this instance is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="ordinal"/> is negative, or not below <see cref="MaxColumns"/>.
    /// </exception>
    public ColumnSet With(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, MaxColumns);

        var word = ordinal / WordBits;
        var bit = 1UL << (ordinal % WordBits);

        if (word == 0)
        {
            return new ColumnSet(_inline | bit, _overflow);
        }

        if (Contains(ordinal))
        {
            return this;
        }

        var overflow = OverflowCopy(word);

        overflow[word - 1] |= bit;

        return new ColumnSet(_inline, overflow);
    }

    /// <summary>Determines whether the set contains <paramref name="ordinal"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns><see langword="true"/> if present; negative or unreachable ordinals are never present.</returns>
    public bool Contains(int ordinal)
    {
        if (ordinal < 0)
        {
            return false;
        }

        var word = ordinal / WordBits;

        return word < WordCount && (WordAt(word) & (1UL << (ordinal % WordBits))) != 0;
    }

    /// <inheritdoc />
    public bool Equals(ColumnSet other)
    {
        var words = Math.Max(WordCount, other.WordCount);

        for (var i = 0; i < words; i++)
        {
            if (WordOrZero(i) != other.WordOrZero(i))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ColumnSet other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        // Trailing zero words never contribute, so equal sets hash equally whatever their array length.
        var hash = new HashCode();
        var last = WordCount - 1;

        while (last > 0 && WordAt(last) == 0)
        {
            last--;
        }

        for (var i = 0; i <= last; i++)
        {
            hash.Add(WordAt(i));
        }

        return hash.ToHashCode();
    }

    /// <summary>Gets an allocation-free enumerator over the ordinals, in ascending order.</summary>
    /// <returns>The enumerator.</returns>
    public Enumerator GetEnumerator() => new(this);

    /// <summary>Determines whether two sets contain the same ordinals.</summary>
    /// <param name="left">The first set.</param>
    /// <param name="right">The second set.</param>
    /// <returns><see langword="true"/> if equal.</returns>
    public static bool operator ==(ColumnSet left, ColumnSet right) => left.Equals(right);

    /// <summary>Determines whether two sets differ.</summary>
    /// <param name="left">The first set.</param>
    /// <param name="right">The second set.</param>
    /// <returns><see langword="true"/> if different.</returns>
    public static bool operator !=(ColumnSet left, ColumnSet right) => !left.Equals(right);

    /// <summary>A private copy of the overflow words, grown to hold at least <paramref name="words"/>.</summary>
    private ulong[] OverflowCopy(int words)
    {
        var copy = new ulong[Math.Max(words, _overflow?.Length ?? 0)];

        _overflow?.CopyTo(copy, 0);

        return copy;
    }

    private ulong WordAt(int index) => index == 0 ? _inline : _overflow![index - 1];

    private ulong WordOrZero(int index) => index < WordCount ? WordAt(index) : 0UL;

    /// <summary>Enumerates the ordinals of a <see cref="ColumnSet"/> without allocating.</summary>
    public struct Enumerator
    {
        private readonly ColumnSet _set;
        private int _word;
        private ulong _remaining;
        private int _current;

        internal Enumerator(ColumnSet set)
        {
            _set = set;
            _word = 0;
            _remaining = set._inline;
            _current = -1;
        }

        /// <summary>Gets the ordinal at the current position.</summary>
        public readonly int Current => _current;

        /// <summary>Advances to the next ordinal.</summary>
        /// <returns><see langword="false"/> when the set is exhausted.</returns>
        public bool MoveNext()
        {
            while (_remaining == 0)
            {
                _word++;

                if (_word >= _set.WordCount)
                {
                    return false;
                }

                _remaining = _set.WordAt(_word);
            }

            _current = (_word * WordBits) + BitOperations.TrailingZeroCount(_remaining);
            _remaining &= _remaining - 1;

            return true;
        }
    }
}
