using System;
using Torpor.Sessions.Joins.Coalescing;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>
/// Renders a statement as text with one dialect and the driver's placeholder style: it creates the
/// writer, lets the statement dispatch to the dialect, and takes the text once.
/// </summary>
internal sealed class SqlRenderer
{
    private readonly ISqlDialect _dialect;
    private readonly PlaceholderStyle _placeholders;

    public SqlRenderer(ISqlDialect dialect, PlaceholderStyle placeholders)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        PlaceholderWriter.ThrowIfUndefined(placeholders, nameof(placeholders));

        _dialect = dialect;
        _placeholders = placeholders;
    }

    /// <summary>Renders <paramref name="statement"/>.</summary>
    /// <param name="statement">The statement.</param>
    /// <returns>The SQL text.</returns>
    public string Render(SqlStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);

        var writer = new SqlTextWriter(_dialect, _placeholders);

        statement.Accept(writer);

        return writer.ToString();
    }

    /// <summary>
    /// Renders the statements that write many links at once, or <see langword="null"/> when the
    /// dialect has none.
    /// </summary>
    /// <param name="shape">The columns written from arrays.</param>
    /// <returns>The statements.</returns>
    public JoinArraySql? RenderJoinArrays(JoinArrayShape shape)
    {
        if (_dialect is not IJoinArrayDialect arrays)
        {
            return null;
        }

        var insert = new SqlTextWriter(_dialect, _placeholders);
        var delete = new SqlTextWriter(_dialect, _placeholders);

        arrays.WriteArrayInsert(shape, insert);
        arrays.WriteArrayDelete(shape, delete);

        return new JoinArraySql(insert.ToString(), delete.ToString(), shape.Columns.Length);
    }
}
