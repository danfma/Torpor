using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// Selects every column of the entity; with a lock node (ADR-0020) the select is wrapped in the
/// statement that locks its rows, which binds nothing more.
/// </summary>
internal sealed class SelectShape<TEntity>(
    EntityShape shape,
    Order<TEntity>[] orders,
    int skip,
    int? take,
    SqlRowLock? rowLock
) : PagedSelectShape<TEntity>(shape, orders, skip, take)
    where TEntity : class
{
    private readonly EntityShape _shape = shape;

    protected override SqlStatement Select(
        TableName table,
        SqlExpression? where,
        SqlOrder[] orders,
        ParameterReference? limit,
        ParameterReference? offset
    )
    {
        // Not ShapeColumns.Of: the ordinal array it takes would cost every entity query bytes.
        var columns = new ColumnReference[_shape.ColumnCount];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = ColumnReference.Named(_shape.ColumnAt(i));
        }

        var select = SelectStatement.From(table, columns, where, orders, limit, offset);

        return rowLock is null ? select : LockingSelectStatement.Of(select, rowLock);
    }
}
