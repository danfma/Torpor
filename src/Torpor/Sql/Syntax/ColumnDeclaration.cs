using System;

namespace Torpor.Sql.Syntax;

/// <summary>One column of a <see cref="CreateTableStatement"/>.</summary>
public sealed class ColumnDeclaration
{
    private ColumnDeclaration(string name, ColumnType type, bool isNullable)
    {
        Name = name;
        Type = type;
        IsNullable = isNullable;
    }

    /// <summary>Gets the column, unquoted.</summary>
    public string Name { get; }

    /// <summary>Gets the type.</summary>
    public ColumnType Type { get; }

    /// <summary>Gets whether the column accepts NULL.</summary>
    public bool IsNullable { get; }

    /// <summary>Declares a column.</summary>
    /// <param name="name">The column, unquoted.</param>
    /// <param name="type">The type.</param>
    /// <param name="isNullable">Whether the column accepts NULL.</param>
    /// <returns>The column.</returns>
    public static ColumnDeclaration Of(string name, ColumnType type, bool isNullable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(type);

        return new ColumnDeclaration(name, type, isNullable);
    }
}
