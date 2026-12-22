using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A <c>SELECT</c> statement projecting explicit expressions from an aliased table joined to one or
/// more inner-joined tables, with an optional <c>WHERE</c> condition (ADR-0035, Decision 4).
/// </summary>
public sealed class JoinSelectStatement : SqlStatement
{
    private readonly SqlExpression[] _columns;
    private readonly InnerJoinClause[] _joins;

    private JoinSelectStatement(
        TableAlias table,
        SqlExpression[] columns,
        InnerJoinClause[] joins,
        SqlExpression? where
    )
    {
        Table = table;
        _columns = columns;
        _joins = joins;
        Where = where;
    }

    /// <summary>Gets the primary table and its alias.</summary>
    public TableAlias Table { get; }

    /// <summary>Gets the projected expressions, in order; never empty.</summary>
    public ReadOnlySpan<SqlExpression> Columns => _columns;

    /// <summary>Gets the inner join clauses, in order; never empty.</summary>
    public ReadOnlySpan<InnerJoinClause> Joins => _joins;

    /// <summary>Gets the <c>WHERE</c> condition, or <see langword="null"/> when omitted.</summary>
    public SqlExpression? Where { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>
    /// Creates a joined <c>SELECT</c> projecting <paramref name="columns"/> from
    /// <paramref name="table"/> joined with <paramref name="joins"/>.
    /// </summary>
    /// <param name="table">The primary table and its alias.</param>
    /// <param name="columns">The projected expressions, in order; copied.</param>
    /// <param name="joins">The inner join clauses, in order; copied.</param>
    /// <param name="where">The optional <c>WHERE</c> predicate.</param>
    /// <returns>The statement.</returns>
    /// <remarks>
    /// Table alias uniqueness uses <see cref="StringComparer.Ordinal"/> because dialects quote
    /// identifiers, making aliases such as <c>"t"</c> and <c>"T"</c> distinct in PostgreSQL.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="columns"/> or <paramref name="joins"/> is empty or holds a null element,
    /// <paramref name="where"/> is an <see cref="AliasedColumn"/>, or two table aliases repeat by
    /// ordinal comparison.
    /// </exception>
    public static JoinSelectStatement From(
        TableAlias table,
        ReadOnlySpan<SqlExpression> columns,
        ReadOnlySpan<InnerJoinClause> joins,
        SqlExpression? where = null
    )
    {
        ArgumentNullException.ThrowIfNull(table);
        SyntaxList.ThrowIfEmptyOrHoldsNull(columns, nameof(columns));
        SyntaxList.ThrowIfEmptyOrHoldsNull(joins, nameof(joins));

        if (where is AliasedColumn)
        {
            throw new ArgumentException(
                "An AliasedColumn is a projection expression and cannot be used as a WHERE predicate.",
                nameof(where)
            );
        }

        var aliases = new HashSet<string>(joins.Length + 1, StringComparer.Ordinal) { table.Alias };

        foreach (var join in joins)
        {
            if (!aliases.Add(join.Table.Alias))
            {
                throw new ArgumentException(
                    $"Table alias '{join.Table.Alias}' is used more than once in the joined SELECT.",
                    nameof(joins)
                );
            }
        }

        return new JoinSelectStatement(table, columns.ToArray(), joins.ToArray(), where);
    }
}
