using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The entities of the call a stateless write source is running (ADR-0033, Decision 4), held only
/// while the call runs: one entity in a field, a caller's <see cref="IReadOnlyList{T}"/> as it is, or
/// any other collection copied once into an array rented from the shared pool. Every way of holding
/// is given back, with nothing left in it, by <see cref="Release"/>. A mutable struct, a field of
/// its source.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct StatelessCallElements<TEntity>
    where TEntity : class
{
    private TEntity? _single;
    private IReadOnlyList<TEntity>? _list;
    private TEntity[]? _rented;
    private int _count;

    /// <summary>Gets the number of elements of the call; zero when none is held.</summary>
    public readonly int Count => _count;

    /// <summary>Gets whether nothing is held: no entity, no list and no rented array.</summary>
    public readonly bool IsEmpty => _single is null && _list is null && _rented is null;

    /// <summary>Holds the one entity of a single write.</summary>
    /// <param name="entity">The entity.</param>
    public void Hold(TEntity entity)
    {
        _single = entity;
        _count = 1;
    }

    /// <summary>
    /// Holds the entities of a multiple call: a list as it is, which is read by index and never
    /// copied, and any other collection copied once into a rented array.
    /// </summary>
    /// <param name="entities">The caller's collection.</param>
    /// <param name="count">The number of elements, as the collection reported it when the call began.</param>
    /// <exception cref="InvalidOperationException">
    /// A collection that is not a list enumerated another number of elements than it reported.
    /// </exception>
    public void Hold(IReadOnlyCollection<TEntity> entities, int count)
    {
        _count = count;

        if (entities is IReadOnlyList<TEntity> list)
        {
            _list = list;

            return;
        }

        _rented = Copy(entities, count);
    }

    /// <summary>Gets an element of the call.</summary>
    /// <param name="index">The element's position, from zero.</param>
    /// <returns>The element; an element of a collection that held a null is returned as the null it is.</returns>
    /// <exception cref="InvalidOperationException">
    /// The call holds no such element, or the list it reads in place changed size since it began.
    /// </exception>
    public readonly TEntity At(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new InvalidOperationException(
                "The stateless write source holds no such element: it holds the elements of the call that is running."
            );
        }

        if (_rented is { } rented)
        {
            return rented[index];
        }

        if (_list is { } list)
        {
            ThrowIfChanged(list);

            return list[index];
        }

        return _single!;
    }

    /// <summary>
    /// Throws when the list the call reads in place has another size than when the call began: its
    /// elements are read by index, so an element added or removed would move the ones still to be
    /// written. A call that holds an entity or a copy has nothing to check.
    /// </summary>
    /// <exception cref="InvalidOperationException">The list changed size while the call ran.</exception>
    public readonly void ThrowIfChanged()
    {
        if (_list is { } list)
        {
            ThrowIfChanged(list);
        }
    }

    /// <summary>Forgets every element and gives back, cleared, what was rented; nothing is held afterwards.</summary>
    public void Release()
    {
        _single = null;
        _list = null;
        _count = 0;

        if (_rented is { } rented)
        {
            // Cleared, so the pool does not keep the entities of a finished call alive.
            ArrayPool<TEntity>.Shared.Return(rented, clearArray: true);
            _rented = null;
        }
    }

    private readonly void ThrowIfChanged(IReadOnlyList<TEntity> list)
    {
        if (list.Count != _count)
        {
            throw new InvalidOperationException(
                $"The collection changed while the call was running: it held {_count} elements when the call began and holds {list.Count} now. A collection passed to a multiple call must not change until the call returns."
            );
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
                    throw Misreported(count, "more");
                }

                rented[index++] = entity;
            }

            if (index != count)
            {
                throw Misreported(count, index.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch
        {
            ArrayPool<TEntity>.Shared.Return(rented, clearArray: true);

            throw;
        }

        return rented;
    }

    private static InvalidOperationException Misreported(int reported, string enumerated) =>
        new(
            $"The collection reported {reported} elements and enumerated {enumerated}: a collection passed to a multiple call must enumerate as many elements as it reports."
        );
}
