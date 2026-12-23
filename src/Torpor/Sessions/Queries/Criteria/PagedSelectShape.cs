using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The part every select of a criteria shares: the columns and sort keys as syntax, and paging
/// parameters and bindings in limit-then-offset order.
/// </summary>
internal abstract class PagedSelectShape<TEntity>(
    EntityShape shape,
    Order<TEntity>[] orders,
    int skip,
    int? take
) : CriteriaCommandShape
    where TEntity : class
{
    /// <summary>Gets the entity's shape, kept here only: a second field would cost every query bytes.</summary>
    protected EntityShape Shape => shape;

    protected sealed override SqlStatement Statement(SqlExpression? where, int parameter)
    {
        var syntaxOrders = new SqlOrder[orders.Length];

        for (var i = 0; i < syntaxOrders.Length; i++)
        {
            syntaxOrders[i] = orders[i].Syntax();
        }

        var limit = take.HasValue ? ParameterReference.At(parameter++) : null;
        var offset = skip > 0 ? ParameterReference.At(parameter) : null;

        return Select(shape.Table, where, syntaxOrders, limit, offset);
    }

    internal sealed override void Bind(ParameterSink sink)
    {
        if (take is { } limit)
        {
            sink.Add(limit);
        }

        if (skip > 0)
        {
            sink.Add(skip);
        }
    }

    protected abstract SqlStatement Select(
        TableName table,
        SqlExpression? where,
        SqlOrder[] orders,
        ParameterReference? limit,
        ParameterReference? offset
    );
}
