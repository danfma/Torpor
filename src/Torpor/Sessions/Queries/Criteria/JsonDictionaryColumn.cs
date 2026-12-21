using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated <c>jsonb</c> string-key dictionary-root column descriptor (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TDocument">The non-null dictionary document type.</typeparam>
/// <typeparam name="TEntry">The child path descriptor returned by <see cref="Entry"/>.</typeparam>
public sealed class JsonDictionaryColumn<TEntity, TDocument, TEntry>
    : JsonColumn<TEntity, TDocument>
    where TEntity : class
    where TDocument : notnull
{
    private readonly Func<EntityShape, int, string[], TEntry> _entryFactory;

    private JsonDictionaryColumn(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo,
        Func<EntityShape, int, string[], TEntry> entryFactory
    )
        : base(shape, ordinal, typeInfo)
    {
        ArgumentNullException.ThrowIfNull(entryFactory);
        _entryFactory = entryFactory;
    }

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

    /// <summary>Returns a child descriptor rooted at the raw wire dictionary key <paramref name="key"/>.</summary>
    public TEntry Entry(string key)
    {
        JsonPathGuard.ValidateScalarKey(key, nameof(key));

        return _entryFactory(Shape, Ordinal, [key]);
    }

    /// <summary>Creates dictionary-root metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonDictionaryColumn<TEntity, TDocument, TEntry> Generated(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo,
        Func<EntityShape, int, string[], TEntry> entryFactory
    ) => new(shape, ordinal, typeInfo, entryFactory);
}
