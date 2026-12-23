using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Selects the distinct rows of some columns, with the criteria's filter, order and paging.</summary>
internal sealed class DistinctSelectShape<TEntity>(
    EntityShape shape,
    int[] ordinals,
    Order<TEntity>[] orders,
    int skip,
    int? take
) : PagedSelectShape<TEntity>(shape, orders, skip, take)
    where TEntity : class
{
    private readonly ColumnReference[] _columns = ShapeColumns.Of(shape, ordinals);

    protected override SqlStatement Select(
        TableName table,
        SqlExpression? where,
        SqlOrder[] orders,
        ParameterReference? limit,
        ParameterReference? offset
    ) => DistinctSelectStatement.From(table, _columns, where, orders, limit, offset);
}
