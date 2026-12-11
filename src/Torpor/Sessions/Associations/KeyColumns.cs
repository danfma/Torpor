using System;
using System.Linq;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The columns of one key as an association names them (ADR-0026): a foreign key or an owner key,
/// in the order of the key's leaves. One column for an ordinary key, several for a composite one.
/// Built once with the mapping, never on a hot path.
/// </summary>
public sealed class KeyColumns : IEquatable<KeyColumns>
{
    private readonly string[] _names;

    private KeyColumns(string[] names) => _names = names;

    /// <summary>Gets the number of columns.</summary>
    public int Count => _names.Length;

    /// <summary>Gets whether the key has more than one column.</summary>
    public bool IsComposite => _names.Length > 1;

    /// <summary>Gets the column names, in key order.</summary>
    public ReadOnlySpan<string> Names => _names;

    /// <summary>Gets the name of the column at <paramref name="index"/>.</summary>
    /// <param name="index">The position in key order.</param>
    public string this[int index] => _names[index];

    /// <summary>Creates the columns of a key with one column.</summary>
    /// <param name="column">The column name.</param>
    /// <returns>The key columns.</returns>
    public static KeyColumns Of(string column) => new([column]);

    /// <summary>Creates the columns of a key.</summary>
    /// <param name="columns">The column names, in key order; at least one.</param>
    /// <returns>The key columns.</returns>
    /// <exception cref="ArgumentException">No column.</exception>
    public static KeyColumns Of(params ReadOnlySpan<string> columns)
    {
        if (columns.IsEmpty)
        {
            throw new ArgumentException("A key needs at least one column.", nameof(columns));
        }

        return new KeyColumns(columns.ToArray());
    }

    /// <summary>Tells whether the key names a column, by exact name.</summary>
    /// <param name="column">The column name.</param>
    /// <returns><see langword="true"/> when one of the columns has that name.</returns>
    public bool Contains(string column) => Array.IndexOf(_names, column) >= 0;

    /// <summary>Tells whether every column has a name.</summary>
    /// <returns><see langword="true"/> when no column is empty or blank.</returns>
    public bool IsComplete() => _names.All(name => !string.IsNullOrWhiteSpace(name));

    /// <inheritdoc />
    public bool Equals(KeyColumns? other) =>
        other is not null && _names.AsSpan().SequenceEqual(other._names);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as KeyColumns);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();

        foreach (var name in _names)
        {
            hash.Add(name, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>Formats the columns for messages: <c>'tenant_id', 'id'</c>.</summary>
    /// <returns>The quoted names, comma separated.</returns>
    public override string ToString() => string.Join(", ", _names.Select(name => $"'{name}'"));
}
