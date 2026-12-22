using System;

namespace Torpor.Sql.Syntax;

/// <summary>A column qualified by a table alias (<c>"alias"."column"</c>).</summary>
public sealed class QualifiedColumnReference : SqlExpression
{
    private QualifiedColumnReference(string alias, string name)
    {
        Alias = alias;
        Name = name;
    }

    /// <summary>Gets the table alias, unquoted.</summary>
    public string Alias { get; }

    /// <summary>Gets the column name, unquoted.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a reference to <paramref name="name"/> qualified by <paramref name="alias"/>.</summary>
    /// <param name="alias">The table alias, unquoted.</param>
    /// <param name="name">The column name, unquoted.</param>
    /// <returns>The qualified column reference.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="alias"/> or <paramref name="name"/> is null, empty, or whitespace.
    /// </exception>
    public static QualifiedColumnReference Of(string alias, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new QualifiedColumnReference(alias, name);
    }
}
