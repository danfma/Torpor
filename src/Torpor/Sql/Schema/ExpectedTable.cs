using System;
using System.Collections.Generic;

namespace Torpor.Sql.Schema;

/// <summary>
/// A table the mappings use, with every column they read or write (ADR-0029). Two entities that
/// map one table share one expected table: the first one names it in messages, and a column is
/// expected once.
/// </summary>
internal sealed class ExpectedTable(TableName table, string entity)
{
    private readonly List<ExpectedColumn> _columns = [];

    /// <summary>Gets the table as the mapping names it.</summary>
    public TableName Table { get; } = table;

    /// <summary>Gets the entity that names the table in messages.</summary>
    public string Entity { get; } = entity;

    /// <summary>Gets the expected columns, in the order they were added.</summary>
    public IReadOnlyList<ExpectedColumn> Columns => _columns;

    /// <summary>Adds a column, unless a column of that name is expected already.</summary>
    /// <param name="column">The column.</param>
    public void Add(ExpectedColumn column)
    {
        if (!Contains(column.Name))
        {
            _columns.Add(column);
        }
    }

    /// <summary>Whether a column of that exact name is expected.</summary>
    /// <param name="name">The column name.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Contains(string name) =>
        _columns.Exists(column => string.Equals(column.Name, name, StringComparison.Ordinal));
}
