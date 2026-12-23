using System;

namespace Torpor.Sql.Schema;

/// <summary>A column of a table.</summary>
internal readonly record struct ColumnAddress
{
    private ColumnAddress(TableName table, string column)
    {
        Table = table;
        Column = column;
    }

    public TableName Table { get; }

    public string Column { get; }

    public static ColumnAddress Of(TableName table, string column)
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        return new ColumnAddress(table, column);
    }
}
