using System;
using System.Collections;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Composes queued members with parallel per-entry flags inside the single <c>_queued</c> slot,
/// exposing a read-only <see cref="IList{T}"/> view so callers cannot desync the flags while
/// <see cref="PersistentBag{T}"/>, its only user, keeps its exact size when nothing is queued.
/// </summary>
internal sealed class QueuedItems<T> : IList<T>
    where T : class
{
    private const string ImmutableMessage =
        "Queued collection entries cannot be mutated through IList<T>.";

    private readonly List<T> _items;
    private readonly List<QueuedEntryFlags> _flags;

    public QueuedItems()
    {
        _items = [];
        _flags = [];
    }

    private QueuedItems(T[] items, QueuedEntryFlags flags)
    {
        _items = new List<T>(items.Length);
        _flags = new List<QueuedEntryFlags>(items.Length);

        foreach (var item in items)
        {
            _items.Add(item);
            _flags.Add(flags);
        }
    }

    private QueuedItems(IList<T> items)
    {
        _items = new List<T>(items.Count);
        _flags = new List<QueuedEntryFlags>(items.Count);

        for (var index = 0; index < items.Count; index++)
        {
            AddEntry(items[index], withRow: false, postBaseline: true);
        }
    }

    private QueuedItems(int capacity)
    {
        _items = new List<T>(capacity);
        _flags = new List<QueuedEntryFlags>(capacity);
    }

    /// <summary>Queues members as entries of the baseline: without a row, and no addition since it.</summary>
    public static QueuedItems<T> OfBaseline(T[] items) => new(items, QueuedEntryFlags.None);

    /// <summary>Queues members as additions since the baseline, without a row.</summary>
    public static QueuedItems<T> OfAdditions(IList<T> items) => new(items);

    public int Count => _items.Count;

    public bool IsReadOnly => true;

    public bool HasAnyWithRow => HasFlag(QueuedEntryFlags.WithRow);

    public bool HasAnyPostBaseline => HasFlag(QueuedEntryFlags.PostBaseline);

    public T this[int index]
    {
        get => _items[index];
        set => throw new NotSupportedException(ImmutableMessage);
    }

    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Contains(T item) => _items.Contains(item);

    public int IndexOf(T item) => _items.IndexOf(item);

    public void CopyTo(T[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

    public void Add(T item) => throw new NotSupportedException(ImmutableMessage);

    public void Insert(int index, T item) => throw new NotSupportedException(ImmutableMessage);

    public bool Remove(T item) => throw new NotSupportedException(ImmutableMessage);

    public void RemoveAt(int index) => throw new NotSupportedException(ImmutableMessage);

    public void Clear() => throw new NotSupportedException(ImmutableMessage);

    public void AddEntry(T item, bool withRow, bool postBaseline)
    {
        _items.Add(item);
        _flags.Add(FlagsFor(withRow, postBaseline));
    }

    public bool MarkBaseline(CollectionLoader<T> loader)
    {
        var hasAnyWithRow = false;

        for (var index = 0; index < _items.Count; index++)
        {
            var item = _items[index];

            var withRow =
                item is not null && CollectionMembership.IsRowStanding(loader.StandingOf(item));

            _flags[index] = withRow ? QueuedEntryFlags.WithRow : QueuedEntryFlags.None;
            hasAnyWithRow |= withRow;
        }

        return hasAnyWithRow;
    }

    public void KeepOnlyUntracked(CollectionLoader<T> loader)
    {
        var kept = 0;

        for (var index = 0; index < _items.Count; index++)
        {
            var member = _items[index];

            if (member is not null && loader.StandingOf(member) == EntityStanding.Untracked)
            {
                _items[kept] = member;
                _flags[kept] = QueuedEntryFlags.None;
                kept++;
            }
        }

        var removed = _items.Count - kept;

        if (removed > 0)
        {
            _items.RemoveRange(kept, removed);
            _flags.RemoveRange(kept, removed);
        }
    }

    public bool HoldsInstance(T member)
    {
        foreach (var item in _items)
        {
            if (ReferenceEquals(item, member))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes every occurrence of a member, telling what the removed ones were.</summary>
    public bool Remove(T member, out bool hadRow, out bool postBaseline)
    {
        var removed = false;

        hadRow = false;
        postBaseline = false;

        for (var index = _items.Count - 1; index >= 0; index--)
        {
            if (!ReferenceEquals(_items[index], member))
            {
                continue;
            }

            hadRow |= (_flags[index] & QueuedEntryFlags.WithRow) != 0;
            postBaseline |= (_flags[index] & QueuedEntryFlags.PostBaseline) != 0;
            _items.RemoveAt(index);
            _flags.RemoveAt(index);
            removed = true;
        }

        return removed;
    }

    /// <summary>Keeps only the members a predicate holds for, as entries of the baseline.</summary>
    public void KeepOnly<TState>(TState state, Func<TState, T, bool> keeps)
    {
        var kept = 0;

        for (var index = 0; index < _items.Count; index++)
        {
            var member = _items[index];

            if (keeps(state, member))
            {
                _items[kept] = member;
                _flags[kept] = QueuedEntryFlags.None;
                kept++;
            }
        }

        _items.RemoveRange(kept, _items.Count - kept);
        _flags.RemoveRange(kept, _flags.Count - kept);
    }

    public bool RemoveWithRow(T member)
    {
        var removed = false;

        for (var index = _items.Count - 1; index >= 0; index--)
        {
            if (
                (_flags[index] & QueuedEntryFlags.WithRow) != 0
                && ReferenceEquals(_items[index], member)
            )
            {
                _items.RemoveAt(index);
                _flags.RemoveAt(index);
                removed = true;
            }
        }

        return removed;
    }

    public QueuedItems<T> CloneForRebound(
        CollectionLoader<T>? loader,
        bool forcePostBaseline,
        out List<T>? promotedWithRow
    )
    {
        var clone = new QueuedItems<T>(_items.Count);

        promotedWithRow = null;

        for (var index = 0; index < _items.Count; index++)
        {
            var item = _items[index];

            var withRow =
                loader is not null
                && item is not null
                && CollectionMembership.IsRowStanding(loader.StandingOf(item));

            if (withRow)
            {
                (promotedWithRow ??= []).Add(item!);
            }

            var postBaseline =
                forcePostBaseline || (_flags[index] & QueuedEntryFlags.PostBaseline) != 0;

            clone.AddEntry(item!, withRow, postBaseline);
        }

        return clone;
    }

    private bool HasFlag(QueuedEntryFlags flag)
    {
        for (var index = 0; index < _flags.Count; index++)
        {
            if ((_flags[index] & flag) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static QueuedEntryFlags FlagsFor(bool withRow, bool postBaseline) =>
        (withRow ? QueuedEntryFlags.WithRow : QueuedEntryFlags.None)
        | (postBaseline ? QueuedEntryFlags.PostBaseline : QueuedEntryFlags.None);

    [Flags]
    private enum QueuedEntryFlags : byte
    {
        None = 0,
        WithRow = 1,
        PostBaseline = 2,
    }
}
