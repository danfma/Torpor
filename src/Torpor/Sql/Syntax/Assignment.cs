using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// One <c>column = value</c> of an <see cref="UpdateStatement"/>. It is not a node: it has no
/// <c>Accept</c>, and the dialect writes it while writing the update, through its parts.
/// </summary>
public sealed class Assignment
{
    private Assignment(ColumnReference column, SqlExpression value)
    {
        Column = column;
        Value = value;
    }

    /// <summary>Gets the column assigned to.</summary>
    public ColumnReference Column { get; }

    /// <summary>Gets the value assigned.</summary>
    public SqlExpression Value { get; }

    /// <summary>Creates the assignment <c><paramref name="column"/> = <paramref name="value"/></c>.</summary>
    /// <param name="column">The column assigned to.</param>
    /// <param name="value">The value assigned.</param>
    /// <returns>The assignment.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> or <paramref name="value"/> is null.</exception>
    public static Assignment Of(ColumnReference column, SqlExpression value)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(value);

        return new Assignment(column, value);
    }
}
