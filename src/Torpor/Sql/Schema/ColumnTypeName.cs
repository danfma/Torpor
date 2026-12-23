using System;

namespace Torpor.Sql.Schema;

/// <summary>
/// The name of the type a script writes for a column, by which columns are compared. A type the
/// mapping names is not taken to be the dialect's type of the same spelling: a script that would
/// create one that the database reads as its own is refused.
/// </summary>
internal readonly record struct ColumnTypeName
{
    private ColumnTypeName(string text, bool isNamed)
    {
        Text = text;
        IsNamed = isNamed;
    }

    /// <summary>The name, as messages show it.</summary>
    public string Text { get; }

    /// <summary>Whether the mapping names the type.</summary>
    public bool IsNamed { get; }

    /// <summary>A type the mapping names.</summary>
    public static ColumnTypeName Named(DatabaseTypeName name)
    {
        if (name.Name is null)
        {
            throw new ArgumentException("default(DatabaseTypeName) names no type.", nameof(name));
        }

        return new ColumnTypeName(name.ToString(), isNamed: true);
    }

    /// <summary>A type the dialect writes.</summary>
    public static ColumnTypeName Written(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        return new ColumnTypeName(text, isNamed: false);
    }
}
