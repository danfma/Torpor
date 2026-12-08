using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A SQL membership test against one array parameter: true when the operand equals an element of
/// the array. The dialect decides how an array is matched, so a dialect without array parameters
/// can render it another way.
/// </summary>
public sealed class InArrayPredicate : SqlExpression
{
    private InArrayPredicate(SqlExpression operand, ParameterReference values)
    {
        Operand = operand;
        Values = values;
    }

    /// <summary>Gets the tested expression.</summary>
    public SqlExpression Operand { get; }

    /// <summary>Gets the parameter that holds the array.</summary>
    public ParameterReference Values { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a membership test against one array parameter.</summary>
    /// <param name="operand">The tested expression.</param>
    /// <param name="values">The parameter that holds the array.</param>
    /// <returns>The predicate.</returns>
    public static InArrayPredicate Of(SqlExpression operand, ParameterReference values)
    {
        ArgumentNullException.ThrowIfNull(operand);
        ArgumentNullException.ThrowIfNull(values);

        return new(operand, values);
    }
}
