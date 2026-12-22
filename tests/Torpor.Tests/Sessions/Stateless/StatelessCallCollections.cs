using System;
using System.Collections;
using System.Collections.Generic;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>A collection that is not a list: it counts how often it is enumerated, and can report another count.</summary>
internal sealed class Enumerated<T>(List<T> items, int? reported = null) : IReadOnlyCollection<T>
{
    public int Enumerations { get; private set; }

    public Action? WhileEnumerating { get; init; }

    public int Count => reported ?? items.Count;

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        WhileEnumerating?.Invoke();

        return items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A list that can only be enumerated: reading it by index is a failure.</summary>
internal sealed class EnumeratedList<T>(List<T> items, int? reported = null) : IReadOnlyList<T>
{
    public int Enumerations { get; private set; }

    public int Count => reported ?? items.Count;

    public T this[int index] =>
        throw new InvalidOperationException(
            "A list is copied through its enumerator, never read by index."
        );

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;

        return items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A lazy projection: every read of an element, by index or by enumeration, builds a new one.</summary>
internal sealed class Projected<T>(int count, Func<int, T> build) : IReadOnlyList<T>
{
    public int Count => count;

    public T this[int index] => build(index);

    public IEnumerator<T> GetEnumerator()
    {
        for (var index = 0; index < count; index++)
        {
            yield return build(index);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A collection whose enumerator gives some elements and then throws.</summary>
internal sealed class Faulting<T>(List<T> items, int after, Exception failure)
    : IReadOnlyCollection<T>
{
    public int Count => items.Count;

    public IEnumerator<T> GetEnumerator()
    {
        for (var index = 0; index < after; index++)
        {
            yield return items[index];
        }

        throw failure;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A pure <see cref="IList{T}"/> that does not implement <see cref="IReadOnlyCollection{T}"/>: enumerates once and can misreport its count.</summary>
internal sealed class PureList<T>(List<T> items, int? reported = null) : IList<T>
{
    public int Enumerations { get; private set; }

    public int Count => reported ?? items.Count;

    public bool IsReadOnly => false;

    public T this[int index]
    {
        get =>
            throw new InvalidOperationException("A list is enumerated once, never read by index.");
        set => throw new NotSupportedException();
    }

    public int IndexOf(T item) => items.IndexOf(item);

    public void Insert(int index, T item) => throw new NotSupportedException();

    public void RemoveAt(int index) => throw new NotSupportedException();

    public void Add(T item) => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public bool Contains(T item) => items.Contains(item);

    public void CopyTo(T[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

    public bool Remove(T item) => throw new NotSupportedException();

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;

        return items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A lazy uncounted sequence implementing only <see cref="IEnumerable{T}"/>, tracking enumerations and disposals.</summary>
internal sealed class LazySequence<T>(
    List<T> items,
    int? faultAfter = null,
    Exception? failure = null,
    bool faultOnCurrent = false
) : IEnumerable<T>
{
    public int Enumerations { get; private set; }

    public int Disposals { get; private set; }

    public Action<int>? OnItem { get; init; }

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;

        return new Enumerator(this, items, faultAfter, failure, faultOnCurrent);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class Enumerator(
        LazySequence<T> owner,
        List<T> items,
        int? faultAfter,
        Exception? failure,
        bool faultOnCurrent
    ) : IEnumerator<T>
    {
        private int _index = -1;

        public T Current =>
            faultOnCurrent && faultAfter is { } limit && _index == limit
                ? throw failure ?? new FormatException("The lazy enumerator failed on Current.")
                : items[_index];

        object IEnumerator.Current => Current!;

        public bool MoveNext()
        {
            var next = _index + 1;

            if (faultAfter is { } limit && !faultOnCurrent && next == limit)
            {
                throw failure ?? new FormatException("The lazy enumerator broke.");
            }

            if (next >= items.Count)
            {
                return false;
            }

            _index = next;
            owner.OnItem?.Invoke(next);

            return true;
        }

        public void Reset() => throw new NotSupportedException();

        public void Dispose() => owner.Disposals++;
    }
}

/// <summary>A counted collection that records how often its count is read.</summary>
internal sealed class CountWatched<T>(List<T> items) : IReadOnlyCollection<T>
{
    public int CountReads { get; private set; }

    public int Count
    {
        get
        {
            CountReads++;

            return items.Count;
        }
    }

    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
