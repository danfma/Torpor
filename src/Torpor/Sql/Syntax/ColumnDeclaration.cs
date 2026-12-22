using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// One column of a <see cref="CreateTableStatement"/>. Its type is either the dialect's own text
/// (<see cref="ISchemaDdlDialect.DefaultTypeOf"/>) or a named database type, which is quoted.
/// </summary>
public sealed class ColumnDeclaration
{
    private ColumnDeclaration(
        string name,
        string? typeText,
        DatabaseTypeName? databaseType,
        bool isNullable
    )
    {
        Name = name;
        TypeText = typeText;
        DatabaseType = databaseType;
        IsNullable = isNullable;
    }

    /// <summary>Gets the column, unquoted.</summary>
    public string Name { get; }

    /// <summary>Gets the type as the dialect writes it, or <see langword="null"/> for a named type.</summary>
    public string? TypeText { get; }

    /// <summary>Gets the named database type, or <see langword="null"/>.</summary>
    public DatabaseTypeName? DatabaseType { get; }

    /// <summary>Gets whether the column accepts NULL.</summary>
    public bool IsNullable { get; }

    /// <summary>Declares a column of a type the dialect wrote.</summary>
    /// <param name="name">The column, unquoted.</param>
    /// <param name="typeText">The type, as SQL text of <see cref="ISchemaDdlDialect.DefaultTypeOf"/>.</param>
    /// <param name="isNullable">Whether the column accepts NULL.</param>
    /// <returns>The column.</returns>
    public static ColumnDeclaration Of(string name, string typeText, bool isNullable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeText);

        return new ColumnDeclaration(name, typeText, null, isNullable);
    }

    /// <summary>Declares a column of a named database type.</summary>
    /// <param name="name">The column, unquoted.</param>
    /// <param name="type">The type.</param>
    /// <param name="isNullable">Whether the column accepts NULL.</param>
    /// <returns>The column.</returns>
    public static ColumnDeclaration Of(string name, DatabaseTypeName type, bool isNullable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (type.Name is null)
        {
            throw new ArgumentException("default(DatabaseTypeName) names no type.", nameof(type));
        }

        return new ColumnDeclaration(name, null, type, isNullable);
    }
}
