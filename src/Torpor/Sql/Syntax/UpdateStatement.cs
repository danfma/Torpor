using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// <c>UPDATE table SET assignments WHERE condition</c>. The condition is required: an update of
/// every row would be its own node.
/// </summary>
public sealed class UpdateStatement : SqlStatement
{
    private readonly Assignment[] _assignments;
    private readonly ColumnReference[] _returning;

    private UpdateStatement(
        TableName table,
        Assignment[] assignments,
        SqlExpression where,
        ColumnReference[] returning
    )
    {
        Table = table;
        _assignments = assignments;
        Where = where;
        _returning = returning;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the assignments, in order; never empty.</summary>
    public ReadOnlySpan<Assignment> Assignments => _assignments;

    /// <summary>Gets the <c>WHERE</c> condition.</summary>
    public SqlExpression Where { get; }

    /// <summary>Gets the columns the statement returns (<c>RETURNING</c>); empty when it returns none.</summary>
    public ReadOnlySpan<ColumnReference> Returning => _returning;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an update of the rows of <paramref name="table"/> that match <paramref name="where"/>.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="assignments">The assignments, in order; they are copied.</param>
    /// <param name="where">The <c>WHERE</c> condition.</param>
    /// <param name="returning">The columns to return, copied; none by default.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is <c>default</c>, or <paramref name="assignments"/> is
    /// empty, holds a null element or assigns a column twice; or <paramref name="returning"/> holds a
    /// null element or repeats a column.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="where"/> is null.</exception>
    public static UpdateStatement Of(
        TableName table,
        ReadOnlySpan<Assignment> assignments,
        SqlExpression where,
        ReadOnlySpan<ColumnReference> returning = default
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentNullException.ThrowIfNull(where);

        SyntaxList.ThrowIfEmptyOrHoldsNull(assignments, nameof(assignments));

        SyntaxList.ThrowIfColumnRepeated(
            assignments,
            static assignment => assignment.Column,
            nameof(assignments)
        );

        SyntaxList.ThrowIfHoldsNull(returning, nameof(returning));
        SyntaxList.ThrowIfColumnRepeated(returning, static column => column, nameof(returning));

        return new UpdateStatement(table, assignments.ToArray(), where, returning.ToArray());
    }
}
