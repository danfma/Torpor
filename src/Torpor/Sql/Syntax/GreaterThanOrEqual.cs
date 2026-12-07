using System;

namespace Torpor.Sql.Syntax;

/// <summary>An inclusive upper-bound comparison.</summary>
public sealed class GreaterThanOrEqual : SqlExpression
{
    private GreaterThanOrEqual(SqlExpression left, SqlExpression right)
    {
        Left = left;
        Right = right;
    }

    /// <summary>Gets the left operand.</summary>
    public SqlExpression Left { get; }

    /// <summary>Gets the right operand.</summary>
    public SqlExpression Right { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a comparison with non-null operands.</summary>
    public static GreaterThanOrEqual Of(SqlExpression left, SqlExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(left, right);
    }
}
