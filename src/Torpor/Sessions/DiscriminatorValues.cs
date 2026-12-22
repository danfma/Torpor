using System;
using System.Collections.Generic;
using Torpor.Sql.Binding;

namespace Torpor.Sessions;

/// <summary>The values of a <see cref="DiscriminatorFilter"/>, closed over their provider type.</summary>
internal abstract class DiscriminatorValues
{
    public abstract int Count { get; }

    public abstract void Bind(ParameterSink sink);

    public abstract bool SameValues(DiscriminatorValues other);

    /// <summary>Tells whether every value of <paramref name="other"/> is one of these.</summary>
    public abstract bool Includes(DiscriminatorValues other);

    /// <summary>Tells whether the two hold a value in common.</summary>
    public abstract bool Overlaps(DiscriminatorValues other);

    public abstract int Hash();
}

/// <summary>Values bound as their own provider type, held sorted so equality ignores order.</summary>
internal class DiscriminatorValues<T> : DiscriminatorValues
    where T : notnull, IEquatable<T>, IComparable<T>
{
    protected DiscriminatorValues(T[] values) => Values = values;

    public override int Count => Values.Length;

    protected T[] Values { get; }

    public static DiscriminatorValues<T> From(T[] values) => new(Sorted(values));

    public override void Bind(ParameterSink sink)
    {
        foreach (var value in Values)
        {
            sink.Add(value);
        }
    }

    public override bool SameValues(DiscriminatorValues other) =>
        other.GetType() == GetType()
        && Values.AsSpan().SequenceEqual(((DiscriminatorValues<T>)other).Values);

    public override bool Includes(DiscriminatorValues other)
    {
        if (other is not DiscriminatorValues<T> typed)
        {
            return false;
        }

        foreach (var value in typed.Values)
        {
            if (!Holds(value))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Overlaps(DiscriminatorValues other)
    {
        if (other is not DiscriminatorValues<T> typed)
        {
            return false;
        }

        foreach (var value in typed.Values)
        {
            if (Holds(value))
            {
                return true;
            }
        }

        return false;
    }

    public override int Hash()
    {
        var hash = new HashCode();

        hash.Add(typeof(T));

        foreach (var value in Values)
        {
            hash.Add(value);
        }

        return hash.ToHashCode();
    }

    private bool Holds(T value) => Array.IndexOf(Values, value) >= 0;

    protected static T[] Sorted(T[] values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.Length == 0)
        {
            throw new ArgumentException(
                "A discriminator filter needs at least one value.",
                nameof(values)
            );
        }

        var sorted = (T[])values.Clone();

        foreach (var value in sorted)
        {
            if (value is null)
            {
                throw new ArgumentException(
                    "A discriminator value cannot be null.",
                    nameof(values)
                );
            }
        }

        Array.Sort(
            sorted,
            typeof(T) == typeof(string) ? (IComparer<T>)StringComparer.Ordinal : Comparer<T>.Default
        );

        for (var index = 1; index < sorted.Length; index++)
        {
            if (sorted[index].Equals(sorted[index - 1]))
            {
                throw new ArgumentException(
                    $"The discriminator value '{sorted[index]}' appears twice.",
                    nameof(values)
                );
            }
        }

        return sorted;
    }
}

/// <summary>The labels of a native enum discriminator, bound with the database type.</summary>
internal sealed class NativeEnumValues : DiscriminatorValues<string>
{
    private readonly string _databaseType;

    private NativeEnumValues(string databaseType, string[] labels)
        : base(labels) => _databaseType = databaseType;

    public static NativeEnumValues From(string databaseType, string[] labels) =>
        new(databaseType, Sorted(labels));

    public override void Bind(ParameterSink sink)
    {
        foreach (var label in Values)
        {
            sink.AddWithDatabaseType(label, _databaseType);
        }
    }

    public override bool SameValues(DiscriminatorValues other) =>
        base.SameValues(other)
        && string.Equals(
            _databaseType,
            ((NativeEnumValues)other)._databaseType,
            StringComparison.Ordinal
        );

    public override int Hash() => HashCode.Combine(base.Hash(), _databaseType);
}
