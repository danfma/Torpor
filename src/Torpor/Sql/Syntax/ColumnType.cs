using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The type of a column of a <see cref="CreateTableStatement"/>: a <see cref="TextColumnType"/> or a
/// <see cref="NamedColumnType"/>.
/// </summary>
public abstract class ColumnType
{
    private protected ColumnType() { }
}

/// <summary>A type as the dialect's own text (<see cref="ISchemaDdlDialect.DefaultTypeOf"/>).</summary>
public sealed class TextColumnType : ColumnType
{
    private TextColumnType(string text) => Text = text;

    /// <summary>Gets the SQL text of the type.</summary>
    public string Text { get; }

    /// <summary>A type the dialect wrote.</summary>
    /// <param name="text">The SQL text of <see cref="ISchemaDdlDialect.DefaultTypeOf"/>.</param>
    /// <returns>The type.</returns>
    public static TextColumnType Of(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        return new TextColumnType(text);
    }
}

/// <summary>A named database type, which is quoted.</summary>
public sealed class NamedColumnType : ColumnType
{
    private NamedColumnType(DatabaseTypeName name) => Name = name;

    /// <summary>Gets the name of the type.</summary>
    public DatabaseTypeName Name { get; }

    /// <summary>A named database type.</summary>
    /// <param name="name">The type.</param>
    /// <returns>The type.</returns>
    public static NamedColumnType Of(DatabaseTypeName name)
    {
        if (name.Name is null)
        {
            throw new ArgumentException("default(DatabaseTypeName) names no type.", nameof(name));
        }

        return new NamedColumnType(name);
    }
}
