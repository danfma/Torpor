using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A call of a logical SQL function (design spike, session context): <c>lower(x)</c>,
/// <c>coalesce(x, y)</c>, <c>starts_with(x, y)</c>. The dialect decides how each name is rendered.
/// </summary>
public sealed class FunctionCall : SqlExpression
{
    private FunctionCall(string name, SqlExpression[] arguments)
    {
        Name = name;
        Arguments = arguments;
    }

    /// <summary>Gets the logical function name.</summary>
    public string Name { get; }

    /// <summary>Gets the arguments, in order.</summary>
    public IReadOnlyList<SqlExpression> Arguments { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a call.</summary>
    /// <param name="name">The logical function name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The call.</returns>
    public static FunctionCall Of(string name, params SqlExpression[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(arguments);

        return new(name, arguments);
    }
}
