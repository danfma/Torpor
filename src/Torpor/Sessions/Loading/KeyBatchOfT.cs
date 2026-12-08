using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The keys collected as provider values of type <typeparamref name="T"/>, in the order they were bound.</summary>
/// <typeparam name="T">The provider type.</typeparam>
internal sealed class KeyBatch<T> : KeyBatch
    where T : notnull
{
    private readonly List<T> _values = [];
    private readonly Dictionary<T, int> _slots = [];

    public override int Count => _values.Count;

    /// <summary>Gets the slot of a provider value read back from a row.</summary>
    /// <exception cref="InvalidOperationException">No key holds that value.</exception>
    public int SlotOf(T value) =>
        _slots.TryGetValue(value, out var slot)
            ? slot
            : throw new InvalidOperationException(
                "A row names a key that was not asked for: the data source must bind the array with the keys it was given."
            );

    /// <summary>Finds the slot of a provider value.</summary>
    public bool TryGetSlot(T value, out int slot) => _slots.TryGetValue(value, out slot);

    public void Add(T value)
    {
        if (!_slots.TryAdd(value, _values.Count))
        {
            throw new InvalidOperationException(
                "Two keys of one batch bind the same provider value."
            );
        }

        _values.Add(value);
    }

    public override int SlotOf(DbDataReader reader, int ordinal) =>
        SlotOf(reader.GetFieldValue<T>(ordinal));

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters) =>
        binder.AddArray(parameters, _values.ToArray());
}
