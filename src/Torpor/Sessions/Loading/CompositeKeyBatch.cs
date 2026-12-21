using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The keys of a batch when each has several columns (ADR-0026, Decision 5): one typed array per leaf,
/// bound as one parameter each, and the slot of a row found from its key columns by a combined hash,
/// then by comparing every leaf. A key that fails while it is collected is dropped whole, so the
/// arrays stay aligned. A single-column key never uses it: <see cref="KeyBatch{T}"/> keeps that path.
/// </summary>
internal sealed class CompositeKeyBatch(int width, bool allowDatabaseTypes = false) : KeyBatch
{
    private readonly KeyPart[] _parts = new KeyPart[width];
    private readonly int[] _ordinals = new int[width];
    private readonly Dictionary<int, int> _heads = [];
    private readonly List<int> _next = [];

    private int _count;
    private int _leaf;

    public bool AllowDatabaseTypes => allowDatabaseTypes;

    public override int Count => _count;

    public override void Add<T>(T value)
    {
        var part = NextPart(static () => new KeyPart<T>());

        part.Add(value);
        _leaf++;
    }

    public void AddDatabaseTyped(string value)
    {
        if (value is null)
        {
            Abandon();
            ArgumentNullException.ThrowIfNull(value);
        }

        var part = NextPart(static () => new DatabaseTypedKeyPart());

        part.Add(value);
        _leaf++;
    }

    private TPart NextPart<TPart>(Func<TPart> create)
        where TPart : KeyPart
    {
        if (_leaf >= _parts.Length)
        {
            throw DropKey("A key binds more values than the key columns the batch loads by.");
        }

        if ((_parts[_leaf] ??= create()) is not TPart part)
        {
            throw DropKey("The keys bind more than one provider type.");
        }

        return part;
    }

    public override void EndKey()
    {
        if (_leaf != _parts.Length)
        {
            throw DropKey(
                $"A key of the batch binds {_leaf} value(s), but the key columns are {_parts.Length}."
            );
        }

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
                throw DropKey("Two keys of one batch bind the same provider values.");
            }
        }

        _leaf = 0;
        _next.Add(head);
        _heads[key] = _count;
        _count++;
    }

    public override void ReadKeysFrom(DbDataReader reader, KeyColumns columns)
    {
        for (var leaf = 0; leaf < _ordinals.Length; leaf++)
        {
            _ordinals[leaf] = reader.GetOrdinal(columns[leaf]);
        }
    }

    public override int SlotOf(DbDataReader reader)
    {
        var hash = new HashCode();

        for (var leaf = 0; leaf < _parts.Length; leaf++)
        {
            _parts[leaf].AddHash(ref hash, reader, _ordinals[leaf]);
        }

        var slot = _heads.TryGetValue(hash.ToHashCode(), out var first) ? first : -1;

        while (slot >= 0)
        {
            if (RowMatches(slot, reader))
            {
                return slot;
            }

            slot = _next[slot];
        }

        throw NotAskedFor();
    }

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters)
    {
        foreach (var part in _parts)
        {
            part.Bind(binder, parameters);
        }
    }

    public override void Abandon()
    {
        for (var leaf = 0; leaf < _leaf; leaf++)
        {
            _parts[leaf].RemoveLast();
        }

        _leaf = 0;
    }

    /// <summary>Drops the values the key being collected appended, so every part keeps one value per collected key.</summary>
    private InvalidOperationException DropKey(string message)
    {
        Abandon();

        return new InvalidOperationException(message);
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

    private bool RowMatches(int slot, DbDataReader reader)
    {
        for (var leaf = 0; leaf < _parts.Length; leaf++)
        {
            if (!_parts[leaf].Matches(slot, reader, _ordinals[leaf]))
            {
                return false;
            }
        }

        return true;
    }
}
