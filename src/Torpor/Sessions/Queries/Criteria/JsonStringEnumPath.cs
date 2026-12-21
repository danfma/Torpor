using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// A generated descriptor for a string-serialized enum leaf inside a <c>jsonb</c> document
/// (ADR-0037). Ordering and range comparisons are intentionally omitted because wire text order
/// does not match enum declaration order.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TEnum">The enum type.</typeparam>
public sealed class JsonStringEnumPath<TEntity, TEnum>
    where TEntity : class
    where TEnum : struct, Enum
{
    private readonly string[] _path;
    private readonly Action<TEnum, ParameterSink> _bind;

    private JsonStringEnumPath(
        EntityShape shape,
        int ordinal,
        string[] path,
        Action<TEnum, ParameterSink> bind,
        bool copy
    )
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);
        ArgumentNullException.ThrowIfNull(bind);

        Shape = shape;
        Ordinal = ordinal;
        _path = copy ? JsonPathGuard.CopyPath(path) : JsonPathGuard.TakeOwnedPath(path);
        _bind = bind;
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Compares equality against a defined enum value.</summary>
    public Criterion<TEntity> Eq(TEnum value) => Compare(value, Equality.Of);

    /// <summary>Compares inequality against a defined enum value.</summary>
    public Criterion<TEntity> Ne(TEnum value) => Compare(value, Inequality.Of);

    /// <summary>Tests membership in a copied list of defined enum values; an empty list is FALSE.</summary>
    public Criterion<TEntity> In(params ReadOnlySpan<TEnum> values) =>
        new JsonInCriterion<TEntity, TEnum>(
            Shape,
            Ordinal,
            _path,
            null,
            _bind,
            values,
            JsonPathGuard.ValidateEnumDefined
        );

    /// <summary>Matches a raw provider pattern against the wire enum text.</summary>
    public Criterion<TEntity> Like(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return new JsonValueCriterion<TEntity, string>(
            Shape,
            Ordinal,
            _path,
            null,
            pattern,
            static (value, sink) => sink.Add(value),
            Sql.Syntax.Like.Of
        );
    }

    /// <summary>Tests whether the path is SQL NULL, missing, or JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNull() => JsonPathGuard.IsNull<TEntity>(Shape, Ordinal, _path);

    /// <summary>Tests whether the path is present and not JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNotNull() =>
        JsonPathGuard.IsNotNull<TEntity>(Shape, Ordinal, _path);

    internal static JsonStringEnumPath<TEntity, TEnum> Owned(
        EntityShape shape,
        int ordinal,
        string[] ownedPath,
        Action<TEnum, ParameterSink> bind
    ) => new(shape, ordinal, ownedPath, bind, copy: false);

    private Criterion<TEntity> Compare(
        TEnum value,
        Func<SqlExpression, SqlExpression, SqlExpression> comparison
    )
    {
        JsonPathGuard.ValidateEnumDefined(value, nameof(value));

        return new JsonValueCriterion<TEntity, TEnum>(
            Shape,
            Ordinal,
            _path,
            null,
            value,
            _bind,
            comparison
        );
    }

    /// <summary>Creates string-enum-path metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonStringEnumPath<TEntity, TEnum> Generated(
        EntityShape shape,
        int ordinal,
        string[] path,
        Action<TEnum, ParameterSink> bind
    ) => new(shape, ordinal, path, bind, copy: true);
}
