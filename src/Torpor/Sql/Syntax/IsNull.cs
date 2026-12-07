using System;

namespace Torpor.Sql.Syntax;

/// <summary>A SQL null test.</summary>
public sealed class IsNull : SqlExpression
{
    private IsNull(SqlExpression operand) => Operand = operand;

    /// <summary>Gets the tested operand.</summary>
    public SqlExpression Operand { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a null test.</summary>
    public static IsNull Of(SqlExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new(operand);
    }
}
