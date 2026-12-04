using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>SELECT columns FROM table</c>, with an optional <c>WHERE</c>.</summary>
public sealed class SelectStatement : SqlStatement
{
    private readonly ColumnReference[] _columns;

    private SelectStatement(string table, ColumnReference[] columns, SqlExpression? where)
    {
        Table = table;
        _columns = columns;
        Where = where;
    }

    /// <summary>Gets the table name, unquoted.</summary>
    public string Table { get; }

    /// <summary>Gets the selected columns, in order; never empty.</summary>
    public ReadOnlySpan<ColumnReference> Columns => _columns;

    /// <summary>Gets the <c>WHERE</c> condition, or <see langword="null"/> when there is none.</summary>
    public SqlExpression? Where { get; }

    /// <inheritdoc />
    public override void Accept(ISqlDialect dialect, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(writer);

        dialect.Write(this, writer);
    }

    /// <summary>Creates a select of <paramref name="columns"/> from <paramref name="table"/>.</summary>
    /// <param name="table">The table name, unquoted.</param>
    /// <param name="columns">The selected columns, in order; they are copied.</param>
    /// <param name="where">The <c>WHERE</c> condition, or <see langword="null"/> for none.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is null, empty or whitespace, or <paramref name="columns"/> is empty
    /// or holds a null element.
    /// </exception>
    public static SelectStatement From(
        string table,
        ReadOnlySpan<ColumnReference> columns,
        SqlExpression? where
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);

        return new SelectStatement(table, SyntaxList.CopyNonEmpty(columns, nameof(columns)), where);
    }
}
