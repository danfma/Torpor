using System;

namespace Torpor.Sql.Syntax;

/// <summary>An <c>INNER JOIN table AS alias ON predicate</c> clause.</summary>
public sealed class InnerJoinClause : SqlClause
{
    private InnerJoinClause(TableAlias table, SqlExpression on)
    {
        Table = table;
        On = on;
    }

    /// <summary>Gets the joined table and its alias.</summary>
    public TableAlias Table { get; }

    /// <summary>Gets the join predicate.</summary>
    public SqlExpression On { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an inner join against <paramref name="table"/> matching <paramref name="on"/>.</summary>
    /// <param name="table">The joined table and its alias.</param>
    /// <param name="on">The join predicate.</param>
    /// <returns>The join clause.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> or <paramref name="on"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="on"/> is an <see cref="AliasedColumn"/>.</exception>
    public static InnerJoinClause Of(TableAlias table, SqlExpression on)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(on);

        if (on is AliasedColumn)
        {
            throw new ArgumentException(
                "An AliasedColumn is a projection expression and cannot be used as a join predicate.",
                nameof(on)
            );
        }

        return new InnerJoinClause(table, on);
    }
}
