using System;

namespace Torpor.Sql.Syntax;

/// <summary>Binds a table name to a query alias (<c>"table" AS "alias"</c>).</summary>
public sealed class TableAlias : SqlClause
{
    private TableAlias(TableName table, string alias)
    {
        Table = table;
        Alias = alias;
    }

    /// <summary>Gets the table, with its schema when declared.</summary>
    public TableName Table { get; }

    /// <summary>Gets the table alias, unquoted.</summary>
    public string Alias { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an alias binding for <paramref name="table"/>.</summary>
    /// <param name="table">The table, with its schema when declared.</param>
    /// <param name="alias">The alias, unquoted.</param>
    /// <returns>The table alias clause.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is <c>default</c>, or <paramref name="alias"/> is null, empty, or
    /// whitespace.
    /// </exception>
    public static TableAlias Of(TableName table, string alias)
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);

        return new TableAlias(table, alias);
    }
}
