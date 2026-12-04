using System;

namespace Torpor.Sql.Syntax;

/// <summary>The comparison <c>left = right</c>.</summary>
public sealed class Equality : SqlExpression
{
    private Equality(SqlExpression left, SqlExpression right)
    {
        Left = left;
        Right = right;
    }

    /// <summary>Gets the left operand.</summary>
    public SqlExpression Left { get; }

    /// <summary>Gets the right operand.</summary>
    public SqlExpression Right { get; }

    /// <inheritdoc />
    public override void Accept(ISqlDialect dialect, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(writer);

        dialect.Write(this, writer);
    }

    /// <summary>Creates the comparison <c><paramref name="left"/> = <paramref name="right"/></c>.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The equality.</returns>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static Equality Of(SqlExpression left, SqlExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return new Equality(left, right);
    }
}
