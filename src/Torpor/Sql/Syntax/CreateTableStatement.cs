using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Syntax;

/// <summary><c>CREATE TABLE</c>, with its columns and then its primary key, when it has one.</summary>
public sealed class CreateTableStatement : SqlStatement
{
    private CreateTableStatement(
        TableName table,
        ColumnDeclaration[] columns,
        PrimaryKeyDeclaration? primaryKey
    )
    {
        Table = table;
        Columns = columns;
        PrimaryKey = primaryKey;
    }

    /// <summary>Gets the table.</summary>
    public TableName Table { get; }

    /// <summary>Gets the columns, in order.</summary>
    public IReadOnlyList<ColumnDeclaration> Columns { get; }

    /// <summary>Gets the primary key, or <see langword="null"/> when there is none.</summary>
    public PrimaryKeyDeclaration? PrimaryKey { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer) =>
        SchemaDdlSyntax.RequireDialect(writer, nameof(CreateTableStatement)).Write(this, writer);

    /// <summary>Creates a table without a primary key.</summary>
    /// <param name="table">The table.</param>
    /// <param name="columns">The columns, at least one.</param>
    /// <returns>The statement.</returns>
    public static CreateTableStatement Of(
        TableName table,
        IEnumerable<ColumnDeclaration> columns
    ) => new(table, Checked(table, columns), null);

    /// <summary>Creates a table with a primary key.</summary>
    /// <param name="table">The table.</param>
    /// <param name="columns">The columns, at least one.</param>
    /// <param name="primaryKey">The primary key.</param>
    /// <returns>The statement.</returns>
    public static CreateTableStatement Of(
        TableName table,
        IEnumerable<ColumnDeclaration> columns,
        PrimaryKeyDeclaration primaryKey
    )
    {
        ArgumentNullException.ThrowIfNull(primaryKey);

        return new(table, Checked(table, columns), primaryKey);
    }

    private static ColumnDeclaration[] Checked(
        TableName table,
        IEnumerable<ColumnDeclaration> columns
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentNullException.ThrowIfNull(columns);

        var copied = columns.ToArray();

        if (copied.Length == 0 || Array.IndexOf(copied, null) >= 0)
        {
            throw new ArgumentException(
                "A table needs columns, none of them null.",
                nameof(columns)
            );
        }

        return copied;
    }
}
