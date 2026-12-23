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
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);

        _shape = shape;
        _ordinal = ordinal;
        _jsonPath = null;
        _scalarType = null;
        _descending = descending;
    }

    internal Order(
        EntityShape shape,
        int ordinal,
        string[] jsonPath,
        JsonScalarType? scalarType,
        bool descending
    )
        : this(shape, ordinal, jsonPath, scalarType, descending, copy: true) { }

    private Order(
        EntityShape shape,
        int ordinal,
        string[] jsonPath,
        JsonScalarType? scalarType,
        bool descending,
        bool copy
    )
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);

        if (scalarType is { } scalar)
        {
            JsonPathGuard.ValidateScalarType(scalar, nameof(scalarType));
        }

        _shape = shape;
        _ordinal = ordinal;
        _jsonPath = copy ? JsonPathGuard.CopyPath(jsonPath) : JsonPathGuard.TakeOwnedPath(jsonPath);
        _scalarType = scalarType;
        _descending = descending;
    }

    internal static Order<TEntity> OwnedJson(
        EntityShape shape,
        int ordinal,
        string[] ownedPath,
        JsonScalarType? scalarType,
        bool descending
    ) => new(shape, ordinal, ownedPath, scalarType, descending, copy: false);

    /// <summary>Gets the sort key as a refusal names it.</summary>
    internal string Description =>
        _jsonPath is null
            ? $"column '{_shape.ColumnAt(_ordinal)}'"
            : $"a path inside column '{_shape.ColumnAt(_ordinal)}'";

    /// <summary>Gets whether the key is one of the columns at <paramref name="ordinals"/> itself.</summary>
    internal bool SortsByOneOf(int[] ordinals) =>
        _jsonPath is null && Array.IndexOf(ordinals, _ordinal) >= 0;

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
