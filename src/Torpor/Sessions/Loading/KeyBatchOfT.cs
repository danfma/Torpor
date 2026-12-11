using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The keys of one column, collected as provider values of type <typeparamref name="T"/>, in the order they were bound.</summary>
/// <typeparam name="T">The provider type.</typeparam>
internal sealed class KeyBatch<T> : KeyBatch
    where T : notnull
{
    private readonly List<T> _values = [];
    private readonly Dictionary<T, int> _slots = [];

    private int _valuesOfKey;
    private int _ordinal;

    public override int Count => _values.Count;

    /// <summary>Gets the slot of a provider value read back from a row.</summary>
    /// <exception cref="InvalidOperationException">No key holds that value.</exception>
    public int SlotOf(T value) =>
        _slots.TryGetValue(value, out var slot) ? slot : throw NotAskedFor();

    /// <summary>Finds the slot of a provider value.</summary>
    public bool TryGetSlot(T value, out int slot) => _slots.TryGetValue(value, out slot);

    public override void Add<TValue>(TValue value)
    {
        if (typeof(TValue) != typeof(T))
        {
            Abandon();

            throw new InvalidOperationException("The keys bind more than one provider type.");
        }

        AddValue(Unsafe.As<TValue, T>(ref value));
    }

    /// <summary>Appends the value of the key being collected; the collector's typed path, with no generic virtual call.</summary>
    public void AddValue(T value)
    {
        if (_valuesOfKey++ > 0)
        {
            return;
        }

        if (!_slots.TryAdd(value, _values.Count))
        {
            _valuesOfKey = 0;

            throw new InvalidOperationException(
                "Two keys of one batch bind the same provider value."
            );
        }

        _values.Add(value);
    }

    public override void EndKey()
    {
        var values = _valuesOfKey;

        if (values != 1)
        {
            Abandon();

            throw KeyCollector.MissingValue();
        }

        _valuesOfKey = 0;
    }

    public override void Abandon()
    {
        if (_valuesOfKey > 0)
        {
            // The key's first value was kept; the key as a whole is dropped.
            _slots.Remove(_values[^1]);
            _values.RemoveAt(_values.Count - 1);
        }

        _valuesOfKey = 0;
    }

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters) =>
        binder.AddArray(parameters, _values.ToArray());

    public override void ReadKeysFrom(DbDataReader reader, KeyColumns columns) =>
        _ordinal = reader.GetOrdinal(columns[0]);

    public override int SlotOf(DbDataReader reader) => SlotOf(reader.GetFieldValue<T>(_ordinal));
}
