using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated descriptor for a cast scalar leaf inside a <c>jsonb</c> document (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TValue">The non-null CLR value type.</typeparam>
public class JsonScalarPath<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly string[] _path;
    private readonly JsonScalarType? _scalarType;
    private readonly Action<TValue, ParameterSink> _bind;

    /// <summary>Initializes generated scalar-path metadata against the persistence's cached shape.</summary>
    private protected JsonScalarPath(
        EntityShape shape,
        int ordinal,
        string[] path,
        JsonScalarType? scalarType,
        Action<TValue, ParameterSink> bind,
        bool copy = true
    )
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);
        ArgumentNullException.ThrowIfNull(bind);

        if (scalarType is { } scalar)
        {
            JsonPathGuard.ValidateScalarType(scalar, nameof(scalarType));
        }

        Shape = shape;
        Ordinal = ordinal;
        _path = copy ? JsonPathGuard.CopyPath(path) : JsonPathGuard.TakeOwnedPath(path);
        _scalarType = scalarType;
        _bind = bind;
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    internal string[] Path => _path;

    /// <summary>Compares equality.</summary>
    public Criterion<TEntity> Eq(TValue value) => Compare(value, Equality.Of);

    /// <summary>Compares inequality.</summary>
    public Criterion<TEntity> Ne(TValue value) => Compare(value, Inequality.Of);

    /// <summary>Compares less than.</summary>
    public Criterion<TEntity> Lt(TValue value) => Compare(value, LessThan.Of);

    /// <summary>Compares less than or equal.</summary>
    public Criterion<TEntity> Le(TValue value) => Compare(value, LessThanOrEqual.Of);

    /// <summary>Compares greater than.</summary>
    public Criterion<TEntity> Gt(TValue value) => Compare(value, GreaterThan.Of);

    /// <summary>Compares greater than or equal.</summary>
    public Criterion<TEntity> Ge(TValue value) => Compare(value, GreaterThanOrEqual.Of);

    /// <summary>Tests membership in a copied list; an empty list is FALSE.</summary>
    public Criterion<TEntity> In(params ReadOnlySpan<TValue> values) =>
        new JsonInCriterion<TEntity, TValue>(Shape, Ordinal, _path, _scalarType, _bind, values);

    /// <summary>Tests whether the path is SQL NULL, missing, or JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNull() => JsonPathGuard.IsNull<TEntity>(Shape, Ordinal, _path);

    /// <summary>Tests whether the path is present and not JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNotNull() =>
        JsonPathGuard.IsNotNull<TEntity>(Shape, Ordinal, _path);

    /// <summary>Creates an ascending sort key over the extracted value.</summary>
    public Order<TEntity> Asc() =>
        Order<TEntity>.OwnedJson(Shape, Ordinal, _path, _scalarType, false);

    /// <summary>Creates a descending sort key over the extracted value.</summary>
    public Order<TEntity> Desc() =>
        Order<TEntity>.OwnedJson(Shape, Ordinal, _path, _scalarType, true);

    internal static JsonScalarPath<TEntity, TValue> Owned(
        EntityShape shape,
        int ordinal,
        string[] ownedPath,
        JsonScalarType scalarType,
        Action<TValue, ParameterSink> bind
    ) => new(shape, ordinal, ownedPath, scalarType, bind, copy: false);

    private Criterion<TEntity> Compare(
        TValue value,
        Func<SqlExpression, SqlExpression, SqlExpression> comparison
    )
    {
        JsonPathGuard.ThrowIfReferenceNull(value, nameof(value));

        return new JsonValueCriterion<TEntity, TValue>(
            Shape,
            Ordinal,
            _path,
            _scalarType,
            ValueSnapshot.Copy(value),
            _bind,
            comparison
        );
    }

    /// <summary>Creates scalar-path metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonScalarPath<TEntity, TValue> Generated(
        EntityShape shape,
        int ordinal,
        string[] path,
        JsonScalarType scalarType,
        Action<TValue, ParameterSink> bind
    ) => new(shape, ordinal, path, scalarType, bind, copy: true);
}
