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
