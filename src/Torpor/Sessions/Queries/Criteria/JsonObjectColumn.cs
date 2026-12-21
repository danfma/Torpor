using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated <c>jsonb</c> object-root column descriptor (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TDocument">The non-null object document type.</typeparam>
public sealed class JsonObjectColumn<TEntity, TDocument> : JsonColumn<TEntity, TDocument>
    where TEntity : class
    where TDocument : notnull
{
    private JsonObjectColumn(EntityShape shape, int ordinal, Func<JsonTypeInfo<TDocument>> typeInfo)
        : base(shape, ordinal, typeInfo) { }

    /// <summary>Tests whether the top-level key exists (PostgreSQL: <c>?</c>).</summary>
    public Criterion<TEntity> HasKey(string key)
    {
        JsonPathGuard.ValidateScalarKey(key, nameof(key));

        return new JsonHasKeyCriterion<TEntity>(Shape, Ordinal, null, key);
    }

    /// <summary>Tests whether any listed top-level key exists (PostgreSQL: <c>?|</c>).</summary>
    public Criterion<TEntity> HasAnyKey(params ReadOnlySpan<string> keys) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            null,
            JsonPathGuard.CopyKeys(keys, nameof(keys)),
            all: false
        );

    /// <summary>Tests whether all listed top-level keys exist (PostgreSQL: <c>?&amp;</c>).</summary>
    public Criterion<TEntity> HasAllKeys(params ReadOnlySpan<string> keys) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            null,
            JsonPathGuard.CopyKeys(keys, nameof(keys)),
            all: true
        );

    /// <summary>Creates object-root metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static new JsonObjectColumn<TEntity, TDocument> Generated(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo
    ) => new(shape, ordinal, typeInfo);
}
