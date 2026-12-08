using System;
using System.Collections.Generic;
using System.Numerics;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Finds the position of a staged entry by its identifier: an open-addressing table of entry
/// positions (plus one, zero for an empty slot) that never holds an identifier itself, so it costs
/// 4 B a slot and, when it grows, only integers are garbage. The identifiers stay in the entries,
/// which the table reads back through <see cref="IStagedIdentifiers{TId}"/>.
/// </summary>
/// <remarks>
/// <para>
/// Entries are numbered in the order they are added, from zero: the n-th <see cref="Add"/> indexes
/// entry n. The table has a power-of-two length and probes linearly; it grows (doubling) when it
/// would hold more than three quarters of its slots, and the slot of an identifier is its hash code
/// times a constant (Fibonacci hashing) shifted down to the table's size, so the high bits of the
/// product, which every bit of the hash code reaches, choose the slot.
/// </para>
/// <para>
/// <see cref="Clear"/> keeps the table for the next call. Its cost follows what is cleared: a table
/// that is mostly full is zeroed, one that is mostly empty (a small call after a large one) forgets
/// its entries one by one, so a 64 KB table never costs a small call a 64 KB clear.
/// </para>
/// </remarks>
/// <typeparam name="TId">The identifier type.</typeparam>
internal sealed class StagedIdentifierIndex<TId>
    where TId : notnull, IEquatable<TId>
{
    private const int HashWidth = 32;
    private const int FirstSlots = 8;
    private const int MaxSlots = 1 << 30;
    private const int MaxLoadNumerator = 3;
    private const int MaxLoadDenominator = 4;

    // Zeroing the table costs one write a slot, forgetting an entry costs a hash and a probe, about
    // this many times more: below this share of the slots, forgetting the entries is cheaper.
    private const int ForgetUnderSlotsPerEntry = 16;

    // 2^32 divided by the golden ratio, rounded to odd: the multiplier of Fibonacci hashing.
    private const uint FibonacciMultiplier = 2654435769u;

    private readonly IStagedIdentifiers<TId> _identifiers;

    private int[] _slots = [];
    private int _shift;
    private int _count;

    /// <param name="identifiers">The entries the table indexes.</param>
    public StagedIdentifierIndex(IStagedIdentifiers<TId> identifiers) => _identifiers = identifiers;

    /// <summary>Gets the number of entries indexed.</summary>
    public int Count => _count;

    /// <summary>Finds the entry of an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The entry's position, or -1 when none has that identifier.</returns>
    public int Find(TId id)
    {
        if (_count == 0)
        {
            return -1;
        }

        var mask = _slots.Length - 1;
        var slot = HomeOf(id);

        while (_slots[slot] != 0)
        {
            var entry = _slots[slot] - 1;

            if (EqualityComparer<TId>.Default.Equals(_identifiers.IdentifierAt(entry), id))
            {
                return entry;
            }

            slot = (slot + 1) & mask;
        }

        return -1;
    }

    /// <summary>
    /// Indexes the next entry, which gets the position <see cref="Count"/> had. It does the one probe
    /// that finds the slot for the duplicate check too, so a caller that has just probed with
    /// <see cref="Find"/> pays one more probe, not two.
    /// </summary>
    /// <param name="id">The identifier of the entry, which no earlier entry may have.</param>
    /// <exception cref="ArgumentException">An earlier entry has that identifier.</exception>
    /// <exception cref="InvalidOperationException">The table cannot grow any further.</exception>
    public void Add(TId id)
    {
        if (_count + 1 > CapacityOf(_slots.Length))
        {
            Grow();
        }

        var mask = _slots.Length - 1;
        var slot = HomeOf(id);

        while (_slots[slot] != 0)
        {
            if (
                EqualityComparer<TId>.Default.Equals(
                    _identifiers.IdentifierAt(_slots[slot] - 1),
                    id
                )
            )
            {
                throw new ArgumentException(
                    $"An entry with the identifier '{id}' is staged already.",
                    nameof(id)
                );
            }

            slot = (slot + 1) & mask;
        }

        _slots[slot] = _count + 1;
        _count++;
    }

    /// <summary>
    /// Forgets every entry, keeping the table. The identifiers are read back, so the entries must
    /// still hold them.
    /// </summary>
    public void Clear()
    {
        if (_count >= _slots.Length / ForgetUnderSlotsPerEntry)
        {
            Array.Clear(_slots);
            _count = 0;

            return;
        }

        // Newest first: an entry's probe path holds only older entries, which are still there.
        for (var entry = _count - 1; entry >= 0; entry--)
        {
            var mask = _slots.Length - 1;
            var slot = HomeOf(_identifiers.IdentifierAt(entry));

            while (_slots[slot] != entry + 1)
            {
                slot = (slot + 1) & mask;
            }

            _slots[slot] = 0;
        }

        _count = 0;
    }

    private int HomeOf(TId id) =>
        (int)(
            ((uint)EqualityComparer<TId>.Default.GetHashCode(id) * FibonacciMultiplier) >> _shift
        );

    private void Grow()
    {
        if (_slots.Length >= MaxSlots)
        {
            throw new InvalidOperationException("Too many entities are staged by one call.");
        }

        var slots = new int[Math.Max(FirstSlots, _slots.Length * 2)];

        _slots = slots;
        _shift = HashWidth - BitOperations.Log2((uint)slots.Length);

        var mask = slots.Length - 1;

        for (var entry = 0; entry < _count; entry++)
        {
            var slot = HomeOf(_identifiers.IdentifierAt(entry));

            while (slots[slot] != 0)
            {
                slot = (slot + 1) & mask;
            }

            slots[slot] = entry + 1;
        }
    }

    private static int CapacityOf(int slots) => slots / MaxLoadDenominator * MaxLoadNumerator;
}
