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
    private readonly string[]? _jsonPath;
    private readonly JsonScalarType? _scalarType;
    private readonly bool _descending;

    internal Order(EntityShape shape, int ordinal, bool descending)
        : this(shape, ordinal, null, null, descending) { }

    internal Order(
        EntityShape shape,
        int ordinal,
        string[]? jsonPath,
        JsonScalarType? scalarType,
        bool descending
    )
    {
        _shape = shape;
        _ordinal = ordinal;
        _jsonPath = jsonPath;
        _scalarType = scalarType;
        _descending = descending;
    }

    internal void Validate(EntityShape shape) => Criterion<TEntity>.ValidateShape(_shape, shape);

    internal SqlOrder Syntax()
    {
        var column = ColumnReference.Named(_shape.ColumnAt(_ordinal));

        if (_jsonPath is { } path)
        {
            var extract = JsonPathExtract.Of(column, path, asText: true, _scalarType);

            return _descending ? DescendingJsonOrder.Of(extract) : AscendingJsonOrder.Of(extract);
        }

        return _descending ? DescendingOrder.Of(column) : AscendingOrder.Of(column);
    }
}
