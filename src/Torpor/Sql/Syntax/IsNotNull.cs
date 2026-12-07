using System;

namespace Torpor.Sql.Syntax;

/// <summary>A SQL non-null test.</summary>
public sealed class IsNotNull : SqlExpression
{
    private IsNotNull(SqlExpression operand) => Operand = operand;

    /// <summary>Gets the tested operand.</summary>
    public SqlExpression Operand { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a non-null test.</summary>
    public static IsNotNull Of(SqlExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new(operand);
    }
}
