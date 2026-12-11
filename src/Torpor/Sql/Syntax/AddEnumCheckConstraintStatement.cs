using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>ALTER TABLE table ADD CONSTRAINT name CHECK (check)</c>.</summary>
public sealed class AddEnumCheckConstraintStatement : SqlStatement
{
    private AddEnumCheckConstraintStatement(TableName table, string constraintName, EnumCheck check)
    {
        Table = table;
        ConstraintName = constraintName;
        Check = check;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the name of the constraint, unquoted.</summary>
    public string ConstraintName { get; }

    /// <summary>Gets the condition every row must meet.</summary>
    public EnumCheck Check { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the statement.</summary>
    /// <param name="table">The table.</param>
    /// <param name="constraintName">The constraint name, unquoted.</param>
    /// <param name="check">The condition.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException"><paramref name="table"/> is <c>default</c>, or <paramref name="constraintName"/> is blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    public static AddEnumCheckConstraintStatement Of(
        TableName table,
        string constraintName,
        EnumCheck check
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);
        ArgumentNullException.ThrowIfNull(check);

        return new AddEnumCheckConstraintStatement(table, constraintName, check);
    }
}
