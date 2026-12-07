using System;

namespace Torpor.Sql.Syntax;

/// <summary>A row count, with no ordering or paging.</summary>
public sealed class CountStatement : SqlStatement
{
    private CountStatement(string table, SqlExpression? where)
    {
        Table = table;
        Where = where;
    }

    /// <summary>Gets the table, unquoted.</summary>
    public string Table { get; }

    /// <summary>Gets the optional predicate.</summary>
    public SqlExpression? Where { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a row count.</summary>
    public static CountStatement From(string table, SqlExpression? where)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        return new(table, where);
    }
}
