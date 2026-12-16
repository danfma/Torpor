using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;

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
    private TEntity? _single;
    private TEntity[]? _rented;
    private int _count;

    /// <summary>Gets the number of elements of the call; zero when none is held.</summary>
    public readonly int Count => _count;

    /// <summary>Gets whether nothing is held: no entity and no rented array.</summary>
    public readonly bool IsEmpty => _single is null && _rented is null;

    /// <summary>Holds the one entity of a single write.</summary>
    /// <param name="entity">The entity.</param>
    public void Hold(TEntity entity)
    {
        _single = entity;
        _count = 1;
    }

    /// <summary>
    /// Holds the entities of a multiple call: their references are copied once, through the
    /// collection's enumerator and whatever the collection is (a list is never read by index, because
    /// an indexer may build another instance on every read). The enumerator is user code: when it
    /// throws, what was rented is given back and its exception goes through.
    /// </summary>
    /// <param name="entities">The caller's collection.</param>
    /// <param name="count">The number of elements, as the collection reported it when the call began.</param>
    /// <exception cref="InvalidOperationException">
    /// The collection reported a negative number of elements, or enumerated another number than it
    /// reported.
    /// </exception>
    public void Hold(IReadOnlyCollection<TEntity> entities, int count)
    {
        if (count < 0)
        {
            throw ReportedNegative(count);
        }

        _rented = Copy(entities, count);
        _count = count;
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

    private static TEntity[] Copy(IReadOnlyCollection<TEntity> entities, int count)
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
