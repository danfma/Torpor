using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// <c>DELETE FROM table WHERE condition</c>. The condition is required: a delete of every row would
/// be its own node.
/// </summary>
public sealed class DeleteStatement : SqlStatement
{
    private DeleteStatement(TableName table, SqlExpression where)
    {
        Table = table;
        Where = where;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the <c>WHERE</c> condition.</summary>
    public SqlExpression Where { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a delete of the rows of <paramref name="table"/> that match <paramref name="where"/>.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="where">The <c>WHERE</c> condition.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException"><paramref name="table"/> is <c>default</c>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="where"/> is null.</exception>
    public static DeleteStatement From(TableName table, SqlExpression where)
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentNullException.ThrowIfNull(where);

        return new DeleteStatement(table, where);
    }
}
