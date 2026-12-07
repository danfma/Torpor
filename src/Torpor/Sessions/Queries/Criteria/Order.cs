using System;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>An immutable typed sort key.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public sealed class Order<TEntity>
    where TEntity : class
{
    private readonly EntityShape _shape;
    private readonly int _ordinal;
    private readonly bool _descending;

    internal Order(EntityShape shape, int ordinal, bool descending)
    {
        _shape = shape;
        _ordinal = ordinal;
        _descending = descending;
    }

    internal void Validate(EntityShape shape) => Criterion<TEntity>.ValidateShape(_shape, shape);

    internal SqlOrder Syntax() =>
        _descending
            ? DescendingOrder.Of(ColumnReference.Named(_shape.ColumnAt(_ordinal)))
            : AscendingOrder.Of(ColumnReference.Named(_shape.ColumnAt(_ordinal)));
}
