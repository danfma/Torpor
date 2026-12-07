using System;

namespace Torpor.Sql.Syntax;

/// <summary>A SQL logical negation.</summary>
public sealed class Negation : SqlExpression
{
    private Negation(SqlExpression operand) => Operand = operand;

    /// <summary>Gets the negated operand.</summary>
    public SqlExpression Operand { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a negation.</summary>
    public static Negation Of(SqlExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new(operand);
    }
}
