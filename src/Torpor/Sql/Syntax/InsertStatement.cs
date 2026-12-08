using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>INSERT INTO table (columns) VALUES (values)</c>: one row, one value per column.</summary>
public sealed class InsertStatement : SqlStatement
{
    private readonly ColumnReference[] _columns;
    private readonly SqlExpression[] _values;
    private readonly ColumnReference[] _returning;

    private InsertStatement(
        TableName table,
        ColumnReference[] columns,
        SqlExpression[] values,
        ColumnReference[] returning
    )
    {
        Table = table;
        _columns = columns;
        _values = values;
        _returning = returning;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the inserted columns, in order; never empty.</summary>
    public ReadOnlySpan<ColumnReference> Columns => _columns;

    /// <summary>Gets the values, one per column, in column order.</summary>
    public ReadOnlySpan<SqlExpression> Values => _values;

    /// <summary>Gets the columns the statement returns (<c>RETURNING</c>); empty when it returns none.</summary>
    public ReadOnlySpan<ColumnReference> Returning => _returning;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an insert of one row into <paramref name="table"/>.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">The inserted columns, in order; they are copied.</param>
    /// <param name="values">One value per column, in column order; they are copied.</param>
    /// <param name="returning">The columns to return, copied; none by default.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is <c>default</c>; <paramref name="columns"/> or
    /// <paramref name="values"/> is empty or holds a null element; their counts differ; or a column
    /// is repeated; or <paramref name="returning"/> holds a null element or repeats a column.
    /// </exception>
    public static InsertStatement Into(
        TableName table,
        ReadOnlySpan<ColumnReference> columns,
        ReadOnlySpan<SqlExpression> values,
        ReadOnlySpan<ColumnReference> returning = default
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        SyntaxList.ThrowIfEmptyOrHoldsNull(columns, nameof(columns));
        SyntaxList.ThrowIfEmptyOrHoldsNull(values, nameof(values));

        if (values.Length != columns.Length)
        {
            throw new ArgumentException(
                $"An INSERT needs one value per column: {columns.Length} columns, {values.Length} values.",
                nameof(values)
            );
        }

        SyntaxList.ThrowIfColumnRepeated(columns, static column => column, nameof(columns));
        SyntaxList.ThrowIfHoldsNull(returning, nameof(returning));
        SyntaxList.ThrowIfColumnRepeated(returning, static column => column, nameof(returning));

        return new InsertStatement(table, columns.ToArray(), values.ToArray(), returning.ToArray());
    }
}
