using System;
using System.Collections.Generic;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions;

/// <summary>The values of a <see cref="DiscriminatorFilter"/>, closed over their provider type.</summary>
internal abstract class DiscriminatorValues
{
    public abstract int Count { get; }

    /// <summary>Gets the type the values are bound as.</summary>
    public abstract Type ProviderType { get; }

    /// <summary>Gets the database type the values are bound with, or <see langword="null"/> when none is named.</summary>
    public virtual DatabaseTypeName? DatabaseType => null;

    public abstract void Bind(ParameterSink sink);

    public abstract bool SameValues(DiscriminatorValues other);

    /// <summary>Tells whether every value of <paramref name="other"/>, of the same type, is one of these.</summary>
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

    public override Type ProviderType => typeof(T);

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
        foreach (var value in ((DiscriminatorValues<T>)other).Values)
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
        foreach (var value in ((DiscriminatorValues<T>)other).Values)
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
    private readonly DatabaseTypeName _databaseType;

    // The name as the binder takes it, spelled once so that binding allocates nothing.
    private readonly string _databaseTypeText;

    private NativeEnumValues(DatabaseTypeName databaseType, string[] labels)
        : base(labels)
    {
        _databaseType = databaseType;
        _databaseTypeText = databaseType.ToString();
    }

    public override DatabaseTypeName? DatabaseType => _databaseType;

    public static NativeEnumValues From(string databaseType, string[] labels) =>
        new(DatabaseTypeName.From(databaseType), Sorted(labels));

    public override void Bind(ParameterSink sink)
    {
        foreach (var label in Values)
        {
            sink.AddWithDatabaseType(label, _databaseTypeText);
        }
    }

    public override bool SameValues(DiscriminatorValues other) =>
        base.SameValues(other) && _databaseType == ((NativeEnumValues)other)._databaseType;

    public override int Hash() => HashCode.Combine(base.Hash(), _databaseType);
}
