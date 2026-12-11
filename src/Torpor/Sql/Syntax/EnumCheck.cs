using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The condition that keeps an enum column to the values its mapping accepts (ADR-0021): one node
/// per way an enum is stored, each written by its own <see cref="ISqlDialect"/> overload.
/// </summary>
public abstract class EnumCheck : SqlExpression
{
    internal EnumCheck(string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        Column = column;
    }

    /// <summary>Gets the checked column, unquoted.</summary>
    public string Column { get; }
}
