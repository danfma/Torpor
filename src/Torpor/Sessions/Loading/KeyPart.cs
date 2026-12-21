using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The values one leaf of a composite key takes across the keys of a batch (ADR-0026, Decision 5),
/// typed by the provider type the key's converter produces, so nothing boxes and no generic type is
/// made at run time.
/// </summary>
internal abstract class KeyPart
{
    /// <summary>Removes the value appended last, of a key that was dropped.</summary>
    public abstract void RemoveLast();

    /// <summary>Appends the part's array as one parameter.</summary>
    public abstract void Bind(IParameterBinder binder, DbParameterCollection parameters);

    /// <summary>Adds the hash of the value held for <paramref name="slot"/>.</summary>
    public abstract void AddHash(ref HashCode hash, int slot);

    /// <summary>Adds the hash of the value a row holds in <paramref name="ordinal"/>.</summary>
    public abstract void AddHash(ref HashCode hash, DbDataReader reader, int ordinal);

    /// <summary>Tells whether the values held for two slots are equal.</summary>
    public abstract bool Equal(int slot, int other);

    /// <summary>Tells whether the value a row holds in <paramref name="ordinal"/> is the one held for <paramref name="slot"/>.</summary>
    public abstract bool Matches(int slot, DbDataReader reader, int ordinal);
}

/// <summary>The values of one leaf of a composite key, of provider type <typeparamref name="T"/>.</summary>
/// <typeparam name="T">The provider type the key binds.</typeparam>
internal sealed class KeyPart<T> : KeyPart
    where T : notnull
{
    private readonly List<T> _values = [];

    public int Count => _values.Count;

    public void Add(T value) => _values.Add(value);

    public override void RemoveLast() => _values.RemoveAt(_values.Count - 1);

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters) =>
        binder.AddArray(parameters, _values.ToArray());

    public override void AddHash(ref HashCode hash, int slot) =>
        hash.Add(_values[slot], EqualityComparer<T>.Default);

    public override void AddHash(ref HashCode hash, DbDataReader reader, int ordinal) =>
        hash.Add(reader.GetFieldValue<T>(ordinal), EqualityComparer<T>.Default);

    public override bool Equal(int slot, int other) =>
        EqualityComparer<T>.Default.Equals(_values[slot], _values[other]);

    public override bool Matches(int slot, DbDataReader reader, int ordinal) =>
        EqualityComparer<T>.Default.Equals(_values[slot], reader.GetFieldValue<T>(ordinal));
}

/// <summary>
/// The values of one database-typed text leaf (such as an unmapped native enum) of a composite key:
/// binds as <c>string[]</c> and reads back via <see cref="DbDataReader.GetString(int)"/> rather than
/// <see cref="DbDataReader.GetFieldValue{T}(int)"/> (ADR-0021, Decision 4).
/// </summary>
internal sealed class DatabaseTypedKeyPart : KeyPart
{
    private readonly List<string> _values = [];

    public void Add(string value) => _values.Add(value);

    public override void RemoveLast() => _values.RemoveAt(_values.Count - 1);

    public override void Bind(IParameterBinder binder, DbParameterCollection parameters) =>
        binder.AddArray(parameters, _values.ToArray());

    public override void AddHash(ref HashCode hash, int slot) =>
        hash.Add(_values[slot], StringComparer.Ordinal);

    public override void AddHash(ref HashCode hash, DbDataReader reader, int ordinal) =>
        hash.Add(reader.GetString(ordinal), StringComparer.Ordinal);

    public override bool Equal(int slot, int other) =>
        StringComparer.Ordinal.Equals(_values[slot], _values[other]);

    public override bool Matches(int slot, DbDataReader reader, int ordinal) =>
        StringComparer.Ordinal.Equals(_values[slot], reader.GetString(ordinal));
}
