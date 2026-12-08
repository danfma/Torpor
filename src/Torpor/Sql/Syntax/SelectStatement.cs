using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>SELECT columns FROM table</c>, with an optional <c>WHERE</c>.</summary>
public sealed class SelectStatement : SqlStatement
{
    private readonly ColumnReference[] _columns;
    private readonly SqlOrder[] _orderBy;

    private SelectStatement(
        TableName table,
        ColumnReference[] columns,
        SqlExpression? where,
        SqlOrder[] orderBy,
        ParameterReference? limit,
        ParameterReference? offset
    )
    {
        Table = table;
        _columns = columns;
        Where = where;
        _orderBy = orderBy;
        Limit = limit;
        Offset = offset;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the selected columns, in order; never empty.</summary>
    public ReadOnlySpan<ColumnReference> Columns => _columns;

    /// <summary>Gets the <c>WHERE</c> condition, or <see langword="null"/> when there is none.</summary>
    public SqlExpression? Where { get; }

    /// <summary>Gets the sort keys in precedence order.</summary>
    public ReadOnlySpan<SqlOrder> OrderBy => _orderBy;

    /// <summary>Gets the maximum row count parameter, if present.</summary>
    public ParameterReference? Limit { get; }

    /// <summary>Gets the skipped row count parameter, if present.</summary>
    public ParameterReference? Offset { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a select of <paramref name="columns"/> from <paramref name="table"/>.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">The selected columns, in order; they are copied.</param>
    /// <param name="where">The <c>WHERE</c> condition, or <see langword="null"/> for none.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is <c>default</c>, or <paramref name="columns"/> is empty
    /// or holds a null element.
    /// </exception>
    public static SelectStatement From(
        TableName table,
        ReadOnlySpan<ColumnReference> columns,
        SqlExpression? where
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));

        SyntaxList.ThrowIfEmptyOrHoldsNull(columns, nameof(columns));

        return new SelectStatement(table, columns.ToArray(), where, [], null, null);
    }

    /// <summary>Creates a select with statement-owned ordering and parameterized paging.</summary>
    public static SelectStatement From(
        TableName table,
        ReadOnlySpan<ColumnReference> columns,
        SqlExpression? where,
        ReadOnlySpan<SqlOrder> orderBy,
        ParameterReference? limit,
        ParameterReference? offset
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        SyntaxList.ThrowIfEmptyOrHoldsNull(columns, nameof(columns));

        foreach (var order in orderBy)
        {
            ArgumentNullException.ThrowIfNull(order);
        }

        return new(table, columns.ToArray(), where, orderBy.ToArray(), limit, offset);
    }
}
