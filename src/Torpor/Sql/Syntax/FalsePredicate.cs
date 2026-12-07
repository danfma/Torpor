using System;

namespace Torpor.Sql.Syntax;

/// <summary>The SQL FALSE predicate.</summary>
public sealed class FalsePredicate : SqlExpression
{
    private FalsePredicate() { }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a false predicate.</summary>
    public static FalsePredicate Create() => new();
}
