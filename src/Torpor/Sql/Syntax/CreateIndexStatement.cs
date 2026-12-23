using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>CREATE INDEX</c> over columns of one table.</summary>
public sealed class CreateIndexStatement : SqlStatement
{
    private CreateIndexStatement(TableName table, string indexName, KeyColumns columns)
    {
        Table = table;
        IndexName = indexName;
        Columns = columns;
    }

    /// <summary>Gets the indexed table.</summary>
    public TableName Table { get; }

    /// <summary>Gets the index name, unquoted.</summary>
    public string IndexName { get; }

    /// <summary>Gets the indexed columns, in order.</summary>
    public KeyColumns Columns { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer) =>
        SchemaDdlSyntax.RequireDialect(writer, nameof(CreateIndexStatement)).Write(this, writer);

    /// <summary>Creates the statement.</summary>
    /// <param name="table">The indexed table.</param>
    /// <param name="indexName">The index name, unquoted.</param>
    /// <param name="columns">The indexed columns.</param>
    /// <returns>The statement.</returns>
    public static CreateIndexStatement Of(TableName table, string indexName, KeyColumns columns)
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        ArgumentNullException.ThrowIfNull(columns);

        return new CreateIndexStatement(table, indexName, columns);
    }
}
