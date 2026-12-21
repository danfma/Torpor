using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The entities of the call a stateless write source is running (ADR-0033, Decision 4), held only
/// while the call runs: one entity in a field, or the references of a caller's collection copied once,
/// when the call begins, into an array rented from the shared pool. The call works only on what it
/// holds, so what it verified is what it writes whatever the caller does to its collection
/// afterwards. Every way of holding is given back, with nothing left in it, by <see cref="Release"/>.
/// A mutable struct, a field of its source.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct StatelessCallElements<TEntity>
    where TEntity : class
{
    private const int InitialRentedCapacity = 16;

    private TEntity? _single;
    private TEntity[]? _rented;
    private int _count;

    /// <summary>Gets the number of elements of the call; zero when none is held.</summary>
    public readonly int Count => _count;

    /// <summary>Gets whether nothing is held: no entity and no rented array.</summary>
    public readonly bool IsEmpty => _single is null && _rented is null && _count == 0;

    /// <summary>Holds the one entity of a single write.</summary>
    /// <param name="entity">The entity.</param>
    public void Hold(TEntity entity)
    {
        _single = entity;
        _count = 1;
    }

    /// <summary>
    /// Holds the entities of a counted collection: their references are copied once, through the
    /// collection's enumerator and whatever the collection is (a list is never read by index, because
    /// an indexer may build another instance on every read). The enumerator is user code: when it
    /// throws, what was rented is given back and its exception goes through.
    /// </summary>
    /// <param name="entities">The caller's collection.</param>
    /// <param name="count">The number of elements, as the collection reported it when the call began.</param>
    /// <returns>The number of elements held.</returns>
    /// <exception cref="InvalidOperationException">
    /// The collection reported a negative number of elements, or enumerated another number than it
    /// reported.
    /// </exception>
    public int HoldCounted(IEnumerable<TEntity> entities, int count)
    {
        if (count < 0)
        {
            throw ReportedNegative(count);
        }

        if (count == 0)
        {
            using var enumerator = entities.GetEnumerator();

            if (enumerator.MoveNext())
            {
                throw EnumeratedMore(0);
            }

            return 0;
        }

        _rented = Copy(entities, count);
        _count = count;

        return count;
    }

    /// <summary>
    /// Holds the entities of an uncounted sequence, enumerating it once: an empty sequence rents
    /// nothing, a single element uses the single-entity field, and two or more elements grow through
    /// <see cref="ArrayPool{T}.Shared"/>.
    /// </summary>
    /// <param name="entities">The caller's sequence.</param>
    /// <returns>The number of elements enumerated.</returns>
    public int HoldEnumerated(IEnumerable<TEntity> entities)
    {
        using var enumerator = entities.GetEnumerator();

        if (!enumerator.MoveNext())
        {
            return 0;
        }

        var first = enumerator.Current;

        if (!enumerator.MoveNext())
        {
            _single = first;
            _count = 1;

            return 1;
        }

        var rented = ArrayPool<TEntity>.Shared.Rent(InitialRentedCapacity);
        var count = 2;

        try
        {
            rented[0] = first;
            rented[1] = enumerator.Current;

            while (enumerator.MoveNext())
            {
                if (count == rented.Length)
                {
                    rented = Grow(rented, count);
                }

                rented[count++] = enumerator.Current;
            }
        }
        catch
        {
            ArrayPool<TEntity>.Shared.Return(rented, clearArray: true);

            throw;
        }

        _rented = rented;
        _count = count;

        return count;
    }

    /// <summary>Gets an element of the call.</summary>
    /// <param name="index">The element's position, from zero.</param>
    /// <returns>The element; an element of a collection that held a null is returned as the null it is.</returns>
    /// <exception cref="InvalidOperationException">The call holds no such element.</exception>
    public readonly TEntity At(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new InvalidOperationException(
                "The stateless write source holds no such element: it holds the elements of the call that is running."
            );
        }

        return _rented is { } rented ? rented[index] : _single!;
    }

    /// <summary>
    /// Gets a read-only span over the held elements. Must only be called on the owning field of a
    /// heap-allocated write source, never on a copied struct value, because a single-element span
    /// points into <see cref="_single"/>.
    /// </summary>
    public readonly ReadOnlySpan<TEntity> AsSpan() =>
        _count == 0 ? default
        : _rented is { } rented ? rented.AsSpan(0, _count)
        : MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _single!), 1);

    /// <summary>Forgets every element and gives back, cleared, what was rented; nothing is held afterwards.</summary>
    public void Release()
    {
        _single = null;
        _count = 0;

        if (_rented is { } rented)
        {
            // Cleared, so the pool does not keep the entities of a finished call alive.
            ArrayPool<TEntity>.Shared.Return(rented, clearArray: true);
            _rented = null;
        }
    }

    private static TEntity[] Grow(TEntity[] current, int count)
    {
        var grown = ArrayPool<TEntity>.Shared.Rent(checked(current.Length * 2));

        Array.Copy(current, grown, count);
        ArrayPool<TEntity>.Shared.Return(current, clearArray: true);

        return grown;
    }

    private static TEntity[] Copy(IEnumerable<TEntity> entities, int count)
    {
        var rented = ArrayPool<TEntity>.Shared.Rent(count);

        try
        {
            var index = 0;

            foreach (var entity in entities)
            {
                if (index == count)
                {
                    throw EnumeratedMore(count);
                }

                rented[index++] = entity;
            }

            if (index != count)
            {
                throw EnumeratedFewer(count, index);
            }
        }
        catch
        {
            ArrayPool<TEntity>.Shared.Return(rented, clearArray: true);

            throw;
        }

        return rented;
    }

    private static InvalidOperationException ReportedNegative(int reported) =>
        new(
            $"The collection reported {reported.ToString(CultureInfo.InvariantCulture)} elements: a collection passed to a multiple call must report zero or more."
        );

    private static InvalidOperationException EnumeratedMore(int reported) =>
        new(
            $"The collection reported {reported.ToString(CultureInfo.InvariantCulture)} elements and enumerated more: a collection passed to a multiple call must enumerate as many elements as it reports."
        );

    private static InvalidOperationException EnumeratedFewer(int reported, int enumerated) =>
        new(
            $"The collection reported {reported.ToString(CultureInfo.InvariantCulture)} elements and enumerated {enumerated.ToString(CultureInfo.InvariantCulture)}: a collection passed to a multiple call must enumerate as many elements as it reports."
        );
}
