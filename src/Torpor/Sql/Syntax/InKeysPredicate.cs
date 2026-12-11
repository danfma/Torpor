using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A SQL membership test of a composite key against one array parameter per column (ADR-0026,
/// Decision 5): true when the operands, taken together, equal the elements at one position of the
/// arrays. The dialect decides how the arrays are matched.
/// </summary>
public sealed class InKeysPredicate : SqlExpression
{
    private readonly SqlExpression[] _operands;
    private readonly ParameterReference[] _values;

    private InKeysPredicate(SqlExpression[] operands, ParameterReference[] values)
    {
        _operands = operands;
        _values = values;
    }

    /// <summary>Gets the tested expressions, in key order; there are at least two.</summary>
    public ReadOnlySpan<SqlExpression> Operands => _operands;

    /// <summary>Gets the parameters that hold the arrays, one per operand, in the same order.</summary>
    public ReadOnlySpan<ParameterReference> Values => _values;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a membership test of a composite key against one array parameter per column.</summary>
    /// <param name="operands">The tested expressions, in key order; at least two.</param>
    /// <param name="values">The parameters that hold the arrays, one per operand.</param>
    /// <returns>The predicate.</returns>
    /// <exception cref="ArgumentException">Fewer than two operands, a different number of parameters, or a null element.</exception>
    public static InKeysPredicate Of(
        ReadOnlySpan<SqlExpression> operands,
        ReadOnlySpan<ParameterReference> values
    )
    {
        if (operands.Length < 2 || operands.Length != values.Length)
        {
            throw new ArgumentException(
                "A composite membership test needs at least two operands and one array parameter for each.",
                nameof(operands)
            );
        }

        SyntaxList.ThrowIfHoldsNull(operands, nameof(operands));
        SyntaxList.ThrowIfHoldsNull(values, nameof(values));

        return new InKeysPredicate(operands.ToArray(), values.ToArray());
    }
}
