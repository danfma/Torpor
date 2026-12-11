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
            _valuesOfKey = 0;

            throw new InvalidOperationException("The keys bind more than one provider type.");
        }

        if (_valuesOfKey++ > 0)
        {
            return;
        }

        var typed = Unsafe.As<TValue, T>(ref value);

        if (!_slots.TryAdd(typed, _values.Count))
        {
            _valuesOfKey = 0;

            throw new InvalidOperationException(
                "Two keys of one batch bind the same provider value."
            );
        }

        _values.Add(typed);
    }

    public override void EndKey()
    {
        var values = _valuesOfKey;

        _valuesOfKey = 0;

        if (values != 1)
        {
            if (values > 1)
            {
                // The key's first value was kept; the key as a whole is refused.
                _slots.Remove(_values[^1]);
                _values.RemoveAt(_values.Count - 1);
            }

            throw KeyCollector.MissingValue();
        }
    }

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters) =>
        binder.AddArray(parameters, _values.ToArray());

    public override void ReadKeysFrom(DbDataReader reader, KeyColumns columns) =>
        _ordinal = reader.GetOrdinal(columns[0]);

    public override int SlotOf(DbDataReader reader) => SlotOf(reader.GetFieldValue<T>(_ordinal));
}
