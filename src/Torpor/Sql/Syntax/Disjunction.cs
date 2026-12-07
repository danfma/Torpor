using System;

namespace Torpor.Sql.Syntax;

/// <summary>A group of alternatives joined by OR.</summary>
public sealed class Disjunction : SqlExpression
{
    private readonly SqlExpression[] _terms;

    private Disjunction(SqlExpression[] terms) => _terms = terms;

    /// <summary>Gets the alternatives, in order.</summary>
    public ReadOnlySpan<SqlExpression> Terms => _terms;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a copied group with at least two non-null alternatives.</summary>
    public static Disjunction Of(ReadOnlySpan<SqlExpression> terms)
    {
        SyntaxList.ThrowIfEmptyOrHoldsNull(terms, nameof(terms));

        if (terms.Length < 2)
        {
            throw new ArgumentException(
                "A disjunction requires at least two terms.",
                nameof(terms)
            );
        }

        return new(terms.ToArray());
    }
}
