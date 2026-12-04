using System;

namespace Torpor.Sql.Syntax;

/// <summary>The terms joined by <c>AND</c>, in order.</summary>
public sealed class Conjunction : SqlExpression
{
    private readonly SqlExpression[] _terms;

    private Conjunction(SqlExpression[] terms) => _terms = terms;

    /// <summary>Gets the terms, in order; there are always at least two.</summary>
    public ReadOnlySpan<SqlExpression> Terms => _terms;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the conjunction of <paramref name="terms"/>.</summary>
    /// <param name="terms">The terms, in order; they are copied.</param>
    /// <returns>The conjunction.</returns>
    /// <exception cref="ArgumentException">There are fewer than two terms, or a term is null.</exception>
    public static Conjunction Of(ReadOnlySpan<SqlExpression> terms)
    {
        if (terms.Length < 2)
        {
            throw new ArgumentException("A conjunction needs at least two terms.", nameof(terms));
        }

        SyntaxList.ThrowIfHoldsNull(terms, nameof(terms));

        return new Conjunction(terms.ToArray());
    }
}
