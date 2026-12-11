using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The keys of a batch when each has several columns (ADR-0026, Decision 5): one typed array per leaf,
/// bound as one parameter each, and the slot of a row found from its key columns by a combined hash,
/// then by comparing every leaf. A single-column key never uses it: <see cref="KeyBatch{T}"/> keeps
/// that path.
/// </summary>
internal sealed class CompositeKeyBatch(int width) : KeyBatch
{
    private readonly KeyPart[] _parts = new KeyPart[width];
    private readonly Dictionary<int, int> _heads = [];
    private readonly List<int> _next = [];

    private int _count;
    private int _leaf;

    public override int Count => _count;

    /// <summary>Appends the next leaf of the key being collected.</summary>
    /// <exception cref="InvalidOperationException">The key has more leaves than the batch, or binds another provider type than the first key did.</exception>
    public void Add<T>(T value)
        where T : notnull
    {
        if (_leaf >= _parts.Length)
        {
            throw new InvalidOperationException(
                "A key binds more values than the key columns the batch loads by."
            );
        }

        var part =
            (_parts[_leaf] ??= new KeyPart<T>()) as KeyPart<T>
            ?? throw new InvalidOperationException("The keys bind more than one provider type.");

        part.Add(value);
        _leaf++;
    }

    /// <summary>Closes the key: it bound every leaf, and no other key of the batch binds the same values.</summary>
    /// <exception cref="InvalidOperationException">The key bound fewer leaves than the batch has, or its values repeat a key.</exception>
    public void EndKey()
    {
        if (_leaf != _parts.Length)
        {
            throw new InvalidOperationException(
                $"A key of the batch binds {_leaf} value(s), but the key columns are {_parts.Length}."
            );
        }

        _leaf = 0;

        var hash = new HashCode();

        foreach (var part in _parts)
        {
            part.AddHash(ref hash, _count);
        }

        var key = hash.ToHashCode();
        var head = _heads.TryGetValue(key, out var first) ? first : -1;

        for (var slot = head; slot >= 0; slot = _next[slot])
        {
            if (SameKey(slot, _count))
            {
                throw new InvalidOperationException(
                    "Two keys of one batch bind the same provider values."
                );
            }
        }

        _next.Add(head);
        _heads[key] = _count;
        _count++;
    }

    public override int SlotOf(DbDataReader reader, int ordinal) =>
        throw new InvalidOperationException(
            "A composite key batch finds a row's slot from every key column."
        );

    public override int SlotOf(DbDataReader reader, ReadOnlySpan<int> ordinals)
    {
        var hash = new HashCode();

        for (var leaf = 0; leaf < _parts.Length; leaf++)
        {
            _parts[leaf].AddHash(ref hash, reader, ordinals[leaf]);
        }

        var slot = _heads.TryGetValue(hash.ToHashCode(), out var first) ? first : -1;

        while (slot >= 0)
        {
            if (RowMatches(slot, reader, ordinals))
            {
                return slot;
            }

            slot = _next[slot];
        }

        throw new InvalidOperationException(
            "A row names a key that was not asked for: the data source must bind the arrays with the keys it was given."
        );
    }

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters)
    {
        foreach (var part in _parts)
        {
            part.Bind(binder, parameters);
        }
    }

    private bool SameKey(int slot, int other)
    {
        foreach (var part in _parts)
        {
            if (!part.Equal(slot, other))
            {
                return false;
            }
        }

        return true;
    }

    private bool RowMatches(int slot, DbDataReader reader, ReadOnlySpan<int> ordinals)
    {
        for (var leaf = 0; leaf < _parts.Length; leaf++)
        {
            if (!_parts[leaf].Matches(slot, reader, ordinals[leaf]))
            {
                return false;
            }
        }

        return true;
    }
}
