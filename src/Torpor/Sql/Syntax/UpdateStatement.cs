using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// <c>UPDATE table SET assignments WHERE condition</c>. The condition is required: an update of
/// every row would be its own node.
/// </summary>
public sealed class UpdateStatement : SqlStatement
{
    private readonly Assignment[] _assignments;

    private UpdateStatement(string table, Assignment[] assignments, SqlExpression where)
    {
        Table = table;
        _assignments = assignments;
        Where = where;
    }

    /// <summary>Gets the table name, unquoted.</summary>
    public string Table { get; }

    /// <summary>Gets the assignments, in order; never empty.</summary>
    public ReadOnlySpan<Assignment> Assignments => _assignments;

    /// <summary>Gets the <c>WHERE</c> condition.</summary>
    public SqlExpression Where { get; }

    /// <inheritdoc />
    public override void Accept(ISqlDialect dialect, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(writer);

        dialect.Write(this, writer);
    }

    /// <summary>Creates an update of the rows of <paramref name="table"/> that match <paramref name="where"/>.</summary>
    /// <param name="table">The table name, unquoted.</param>
    /// <param name="assignments">The assignments, in order; they are copied.</param>
    /// <param name="where">The <c>WHERE</c> condition.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is null, empty or whitespace, or <paramref name="assignments"/> is
    /// empty or holds a null element.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="where"/> is null.</exception>
    public static UpdateStatement Of(
        string table,
        ReadOnlySpan<Assignment> assignments,
        SqlExpression where
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentNullException.ThrowIfNull(where);

        return new UpdateStatement(
            table,
            SyntaxList.CopyNonEmpty(assignments, nameof(assignments)),
            where
        );
    }
}
