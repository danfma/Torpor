using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Selects one column of the entity, with the criteria's filter, order and paging.</summary>
internal sealed class ColumnSelectShape<TEntity>(
    EntityShape shape,
    int ordinal,
    Order<TEntity>[] orders,
    int skip,
    int? take
) : PagedSelectShape<TEntity>(shape, orders, skip, take)
    where TEntity : class
{
    private readonly ColumnReference _column = ColumnReference.Named(shape.ColumnAt(ordinal));

    protected override SqlStatement Select(
        TableName table,
        SqlExpression? where,
        SqlOrder[] orders,
        ParameterReference? limit,
        ParameterReference? offset
    ) => SelectStatement.From(table, [_column], where, orders, limit, offset);
}
