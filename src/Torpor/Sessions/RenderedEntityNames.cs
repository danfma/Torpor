using System;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The quoted table and columns of one entity, rendered with the factory's dialect on first use and
/// kept (ADR-0023, Decision 7). Two threads may render the same text at once; both get the same
/// value, so the race is harmless and takes no lock.
/// </summary>
internal sealed class RenderedEntityNames
{
    private readonly ISqlDialect _dialect;
    private readonly EntityShape _shape;

    private volatile string? _table;
    private volatile string[]? _columns;
    private volatile string? _columnList;

    public RenderedEntityNames(ISqlDialect dialect, EntityShape shape)
    {
        _dialect = dialect;
        _shape = shape;
    }

    /// <summary>Gets the table, each part quoted on its own and joined by a dot.</summary>
    public string Table => _table ??= RenderTable();

    /// <summary>Gets the columns, quoted, in shape order.</summary>
    public string[] Columns => _columns ??= RenderColumns();

    /// <summary>Gets the quoted columns in one text, separated by a comma and a space.</summary>
    public string ColumnList => _columnList ??= string.Join(", ", Columns);

    private string RenderTable()
    {
        var table = _shape.Table;

        return table.Schema is { } schema
            ? $"{Quote(schema)}.{Quote(table.Name)}"
            : Quote(table.Name);
    }

    private string[] RenderColumns()
    {
        var columns = new string[_shape.ColumnCount];

        for (var ordinal = 0; ordinal < columns.Length; ordinal++)
        {
            columns[ordinal] = Quote(_shape.ColumnAt(ordinal));
        }

        return columns;
    }

    private string Quote(string identifier)
    {
        var quoted = _dialect.QuoteIdentifier(identifier);

        return string.IsNullOrEmpty(quoted)
            ? throw new InvalidOperationException(
                $"{_dialect.GetType().Name}.QuoteIdentifier returned no text for '{identifier}'."
            )
            : quoted;
    }
}
