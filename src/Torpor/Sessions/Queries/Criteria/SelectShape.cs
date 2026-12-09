using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// Builds SELECT and keeps paging syntax and bindings in limit-then-offset order; with a lock node
/// (ADR-0020) the select is wrapped in the statement that locks its rows, which binds nothing more.
/// </summary>
internal sealed class SelectShape<TEntity>(
    EntityShape shape,
    Order<TEntity>[] orders,
    int skip,
    int? take,
    SqlRowLock? rowLock
) : CriteriaCommandShape
    where TEntity : class
{
    protected override SqlStatement Statement(SqlExpression? where, int parameter)
    {
        var columns = new ColumnReference[shape.ColumnCount];
        var syntaxOrders = new SqlOrder[orders.Length];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = ColumnReference.Named(shape.ColumnAt(i));
        }

        for (var i = 0; i < syntaxOrders.Length; i++)
        {
            syntaxOrders[i] = orders[i].Syntax();
        }

        var limit = take.HasValue ? ParameterReference.At(parameter++) : null;
        var offset = skip > 0 ? ParameterReference.At(parameter) : null;

        var select = SelectStatement.From(shape.Table, columns, where, syntaxOrders, limit, offset);

        return rowLock is null ? select : LockingSelectStatement.Of(select, rowLock);
    }

    internal override void Bind(ParameterSink sink)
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
}
