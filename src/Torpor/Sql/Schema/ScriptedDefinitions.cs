using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Schema;

/// <summary>The columns a script creates, with the definition it types each by.</summary>
internal sealed class ScriptedDefinitions
{
    private readonly Dictionary<TableName, Dictionary<string, ColumnDefinition?>> _tables;

    private ScriptedDefinitions(
        Dictionary<TableName, Dictionary<string, ColumnDefinition?>> tables
    ) => _tables = tables;

    /// <summary>
    /// The definition of a column the script creates, or <see langword="null"/> when it has none.
    /// Ask <see cref="Creates"/> first: a column the script does not create has no entry.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The script does not create the column.</exception>
    public ColumnDefinition? this[ColumnAddress column] => _tables[column.Table][column.Column];

    public bool HasTable(TableName table) => _tables.ContainsKey(table);

    public bool Creates(ColumnAddress column) =>
        _tables.TryGetValue(column.Table, out var columns) && columns.ContainsKey(column.Column);

    public static ScriptedDefinitions Of(IReadOnlyList<ExpectedTable> tables) =>
        new(
            tables.ToDictionary(
                table => table.Table,
                table =>
                    ScriptedColumns
                        .Of(table)
                        .ToDictionary(
                            declared => declared.Column.Name,
                            declared => declared.Column.Definition,
                            StringComparer.Ordinal
                        )
            )
        );
}
