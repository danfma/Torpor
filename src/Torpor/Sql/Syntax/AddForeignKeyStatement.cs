using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>ALTER TABLE ... ADD CONSTRAINT ... FOREIGN KEY</c>, without an action on delete.</summary>
public sealed class AddForeignKeyStatement : SqlStatement
{
    private AddForeignKeyStatement(
        TableName table,
        string constraintName,
        KeyColumns columns,
        TableName target,
        KeyColumns targetColumns
    )
    {
        Table = table;
        ConstraintName = constraintName;
        Columns = columns;
        Target = target;
        TargetColumns = targetColumns;
    }

    /// <summary>Gets the referencing table.</summary>
    public TableName Table { get; }

    /// <summary>Gets the constraint name, unquoted.</summary>
    public string ConstraintName { get; }

    /// <summary>Gets the referencing columns.</summary>
    public KeyColumns Columns { get; }

    /// <summary>Gets the referenced table.</summary>
    public TableName Target { get; }

    /// <summary>Gets the referenced columns.</summary>
    public KeyColumns TargetColumns { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer) =>
        SchemaDdlSyntax.RequireDialect(writer, nameof(AddForeignKeyStatement)).Write(this, writer);

    /// <summary>Creates the statement.</summary>
    /// <param name="table">The referencing table.</param>
    /// <param name="constraintName">The constraint name, unquoted.</param>
    /// <param name="columns">The referencing columns.</param>
    /// <param name="target">The referenced table.</param>
    /// <param name="targetColumns">The referenced columns, as many as <paramref name="columns"/>.</param>
    /// <returns>The statement.</returns>
    public static AddForeignKeyStatement Of(
        TableName table,
        string constraintName,
        KeyColumns columns,
        TableName target,
        KeyColumns targetColumns
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        TableName.ThrowIfDefault(target, nameof(target));
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(targetColumns);

        if (columns.Count != targetColumns.Count)
        {
            throw new ArgumentException(
                $"A foreign key of {columns.Count} column(s) cannot reference {targetColumns.Count}.",
                nameof(targetColumns)
            );
        }

        return new AddForeignKeyStatement(table, constraintName, columns, target, targetColumns);
    }
}
