using System;

namespace Torpor.Sql.Syntax;

/// <summary>A SQL membership test with a nonempty value list.</summary>
public sealed class InPredicate : SqlExpression
{
    private readonly SqlExpression[] _values;

    private InPredicate(SqlExpression operand, SqlExpression[] values)
    {
        Operand = operand;
        _values = values;
    }

    /// <summary>Gets the tested expression.</summary>
    public SqlExpression Operand { get; }

    /// <summary>Gets the alternatives.</summary>
    public ReadOnlySpan<SqlExpression> Values => _values;

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a membership test, copying its nonempty alternatives.</summary>
    public static InPredicate Of(SqlExpression operand, ReadOnlySpan<SqlExpression> values)
    {
        ArgumentNullException.ThrowIfNull(operand);
        SyntaxList.ThrowIfEmptyOrHoldsNull(values, nameof(values));
        return new(operand, values.ToArray());
    }
}
