using System;

namespace Torpor.Sql.Syntax;

/// <summary>A column, by its unquoted name; dialects write it as an identifier.</summary>
public sealed class ColumnReference : SqlExpression
{
    private ColumnReference(string name) => Name = name;

    /// <summary>Gets the column name, unquoted.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public override void Accept(ISqlDialect dialect, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(writer);

        dialect.Write(this, writer);
    }

    /// <summary>Creates a reference to the column <paramref name="name"/>.</summary>
    /// <param name="name">The column name, unquoted.</param>
    /// <returns>The column reference.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null, empty or whitespace.</exception>
    public static ColumnReference Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new ColumnReference(name);
    }
}
