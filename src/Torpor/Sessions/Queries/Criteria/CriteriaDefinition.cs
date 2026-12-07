using System;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The session-free query snapshot; caches only text, never execution bindings.</summary>
internal sealed class CriteriaDefinition<TEntity>
    where TEntity : class
{
    private readonly Criterion<TEntity>? _predicate;
    private readonly Order<TEntity>[] _orders;
    private readonly int _skip;
    private readonly int? _take;

    internal CriteriaDefinition(EntityShape shape)
        : this(shape, null, [], 0, null) { }

    private CriteriaDefinition(
        EntityShape shape,
        Criterion<TEntity>? predicate,
        Order<TEntity>[] orders,
        int skip,
        int? take
    )
    {
        Shape = shape;
        _predicate = predicate;
        _orders = orders;
        _skip = skip;
        _take = take;
        Select = new SelectShape<TEntity>(shape, orders, skip, take);
        Count = new CountShape(shape);
    }

    internal EntityShape Shape { get; }

    internal CriteriaCommandShape Select { get; }

    internal CriteriaCommandShape Count { get; }

    internal CriteriaDefinition<TEntity> Where(Criterion<TEntity> criterion)
    {
        ArgumentNullException.ThrowIfNull(criterion);
        criterion.Validate(Shape);

        return new(
            Shape,
            _predicate is null ? criterion : Restrictions.And(_predicate, criterion),
            _orders,
            _skip,
            _take
        );
    }

    internal CriteriaDefinition<TEntity> OrderBy(Order<TEntity> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        order.Validate(Shape);
        return new(Shape, _predicate, [.. _orders, order], _skip, _take);
    }

    internal CriteriaDefinition<TEntity> Skip(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(Shape, _predicate, _orders, count, _take);
    }

    internal CriteriaDefinition<TEntity> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(Shape, _predicate, _orders, _skip, count);
    }

    internal string Render(CriteriaRenderContext context, CriteriaCommandShape shape) =>
        shape.Render(context, _predicate);

    internal void Bind(ParameterSink sink, CriteriaCommandShape shape)
    {
        _predicate?.Bind(sink);
        shape.Bind(sink);
    }

    internal void BindPredicate(ParameterSink sink) => _predicate?.Bind(sink);
}
