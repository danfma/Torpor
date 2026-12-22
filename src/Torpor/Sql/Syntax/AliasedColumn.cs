using System;

namespace Torpor.Sql.Syntax;

/// <summary>A projected expression paired with an output column alias (<c>expr AS "alias"</c>).</summary>
public sealed class AliasedColumn : SqlExpression
{
    private AliasedColumn(SqlExpression expression, string alias)
    {
        Expression = expression;
        Alias = alias;
    }

    /// <summary>Gets the projected expression.</summary>
    public SqlExpression Expression { get; }

    /// <summary>Gets the output column alias, unquoted.</summary>
    public string Alias { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an aliased projection of <paramref name="expression"/>.</summary>
    /// <param name="expression">The expression to project.</param>
    /// <param name="alias">The output column alias, unquoted.</param>
    /// <returns>The aliased column expression.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="expression"/> is already an <see cref="AliasedColumn"/>, or
    /// <paramref name="alias"/> is null, empty, or whitespace.
    /// </exception>
    public static AliasedColumn Of(SqlExpression expression, string alias)
    {
        ArgumentNullException.ThrowIfNull(expression);

        if (expression is AliasedColumn)
        {
            throw new ArgumentException(
                "An AliasedColumn cannot wrap another AliasedColumn.",
                nameof(expression)
            );
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(alias);

        return new AliasedColumn(expression, alias);
    }
}
