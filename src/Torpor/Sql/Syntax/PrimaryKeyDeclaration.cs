using System;

namespace Torpor.Sql.Syntax;

/// <summary>The primary key of a <see cref="CreateTableStatement"/>.</summary>
public sealed class PrimaryKeyDeclaration
{
    private PrimaryKeyDeclaration(string name, KeyColumns columns)
    {
        Name = name;
        Columns = columns;
    }

    /// <summary>Gets the name of the constraint, unquoted.</summary>
    public string Name { get; }

    /// <summary>Gets the key columns, in key order.</summary>
    public KeyColumns Columns { get; }

    /// <summary>Declares a primary key.</summary>
    /// <param name="name">The name of the constraint, unquoted.</param>
    /// <param name="columns">The key columns, in key order.</param>
    /// <returns>The primary key.</returns>
    public static PrimaryKeyDeclaration Of(string name, KeyColumns columns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(columns);

        return new PrimaryKeyDeclaration(name, columns);
    }
}
