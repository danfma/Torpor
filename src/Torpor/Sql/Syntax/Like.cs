using System;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sql.Syntax;

/// <summary>A provider-text LIKE comparison.</summary>
[SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "ADR-0011 uses SQL/NHibernate LIKE vocabulary; Torpor targets C# consumers."
)]
public sealed class Like : SqlExpression
{
    private Like(SqlExpression left, SqlExpression right)
    {
        Left = left;
        Right = right;
    }

    /// <summary>Gets the value operand.</summary>
    public SqlExpression Left { get; }

    /// <summary>Gets the pattern operand.</summary>
    public SqlExpression Right { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a LIKE comparison with non-null operands.</summary>
    public static Like Of(SqlExpression left, SqlExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(left, right);
    }
}
