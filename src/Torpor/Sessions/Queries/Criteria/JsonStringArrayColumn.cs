using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated <c>jsonb</c> string-collection-root column descriptor (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TDocument">The non-null string-collection document type.</typeparam>
public sealed class JsonStringArrayColumn<TEntity, TDocument> : JsonColumn<TEntity, TDocument>
    where TEntity : class
    where TDocument : notnull
{
    private JsonStringArrayColumn(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo
    )
        : base(shape, ordinal, typeInfo) { }

    /// <summary>Tests whether the array contains <paramref name="value"/> (PostgreSQL: <c>?</c>).</summary>
    public Criterion<TEntity> HasElement(string value)
    {
        JsonPathGuard.ValidateScalarKey(value, nameof(value));

        return new JsonHasKeyCriterion<TEntity>(Shape, Ordinal, null, value);
    }

    /// <summary>Tests whether the array contains any listed element (PostgreSQL: <c>?|</c>).</summary>
    public Criterion<TEntity> HasAnyElement(params ReadOnlySpan<string> values) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            null,
            JsonPathGuard.CopyKeys(values, nameof(values)),
            all: false
        );

    /// <summary>Tests whether the array contains all listed elements (PostgreSQL: <c>?&amp;</c>).</summary>
    public Criterion<TEntity> HasAllElements(params ReadOnlySpan<string> values) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            null,
            JsonPathGuard.CopyKeys(values, nameof(values)),
            all: true
        );

    /// <summary>Creates string-collection-root metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static new JsonStringArrayColumn<TEntity, TDocument> Generated(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo
    ) => new(shape, ordinal, typeInfo);
}
