using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The session-free query snapshot; caches only text, never execution bindings.</summary>
internal sealed class CriteriaDefinition<TEntity>
    where TEntity : class
{
    private readonly Criterion<TEntity>? _predicate;
    private readonly Order<TEntity>[] _orders;
    private readonly int _skip;
    private readonly int? _take;
    private RenderedCriteria? _select;
    private RenderedCriteria? _count;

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
    }

    internal EntityShape Shape { get; }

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

    internal string Render(ISqlDialect dialect, PlaceholderStyle placeholders, bool count)
    {
        ref var cached = ref (count ? ref _count : ref _select);

        if (
            cached is { } rendered
            && ReferenceEquals(rendered.Dialect, dialect)
            && rendered.Placeholders == placeholders
        )
        {
            return rendered.Text;
        }

        var parameter = 0;
        var where = _predicate?.Syntax(ref parameter);
        SqlStatement statement;

        if (count)
        {
            statement = CountStatement.From(Shape.Table, where);
        }
        else
        {
            var columns = new ColumnReference[Shape.ColumnCount];
            var orders = new SqlOrder[_orders.Length];

            for (var i = 0; i < columns.Length; i++)
            {
                columns[i] = ColumnReference.Named(Shape.ColumnAt(i));
            }

            for (var i = 0; i < orders.Length; i++)
            {
                orders[i] = _orders[i].Syntax();
            }

            var limit = _take.HasValue ? ParameterReference.At(parameter++) : null;
            var offset = _skip > 0 ? ParameterReference.At(parameter) : null;
            statement = SelectStatement.From(Shape.Table, columns, where, orders, limit, offset);
        }

        var text = new SqlRenderer(dialect, placeholders).Render(statement);
        cached = new(dialect, placeholders, text);
        return text;
    }

    internal void Bind(ParameterSink sink, bool count)
    {
        _predicate?.Bind(sink);

        if (!count)
        {
            if (_take is { } take)
            {
                sink.Add(take);
            }

            if (_skip > 0)
            {
                sink.Add(_skip);
            }
        }
    }

    private sealed record RenderedCriteria(
        ISqlDialect Dialect,
        PlaceholderStyle Placeholders,
        string Text
    );
}
