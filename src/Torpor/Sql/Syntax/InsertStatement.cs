using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>INSERT INTO table (columns) VALUES (values)</c>: one row, one value per column.</summary>
public sealed class InsertStatement : SqlStatement
{
    private readonly ColumnReference[] _columns;
    private readonly SqlExpression[] _values;

    private InsertStatement(string table, ColumnReference[] columns, SqlExpression[] values)
    {
        Table = table;
        _columns = columns;
        _values = values;
    }

    /// <summary>Gets the table name, unquoted.</summary>
    public string Table { get; }

    /// <summary>Gets the inserted columns, in order; never empty.</summary>
    public ReadOnlySpan<ColumnReference> Columns => _columns;

    /// <summary>Gets the values, one per column, in column order.</summary>
    public ReadOnlySpan<SqlExpression> Values => _values;

    /// <inheritdoc />
    public override void Accept(ISqlDialect dialect, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(writer);

        dialect.Write(this, writer);
    }

    /// <summary>Creates an insert of one row into <paramref name="table"/>.</summary>
    /// <param name="table">The table name, unquoted.</param>
    /// <param name="columns">The inserted columns, in order; they are copied.</param>
    /// <param name="values">One value per column, in column order; they are copied.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is null, empty or whitespace; <paramref name="columns"/> or
    /// <paramref name="values"/> is empty or holds a null element; or their counts differ.
    /// </exception>
    public static InsertStatement Into(
        string table,
        ReadOnlySpan<ColumnReference> columns,
        ReadOnlySpan<SqlExpression> values
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);

        var columnCopy = SyntaxList.CopyNonEmpty(columns, nameof(columns));
        var valueCopy = SyntaxList.CopyNonEmpty(values, nameof(values));

        if (valueCopy.Length != columnCopy.Length)
        {
            throw new ArgumentException(
                $"An INSERT needs one value per column: {columnCopy.Length} columns, {valueCopy.Length} values.",
                nameof(values)
            );
        }

        return new InsertStatement(table, columnCopy, valueCopy);
    }
}
