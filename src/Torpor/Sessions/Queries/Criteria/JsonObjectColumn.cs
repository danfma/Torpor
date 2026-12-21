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

    /// <summary>
    /// Tests whether the top-level key exists (PostgreSQL: <c>?</c>). Throws
    /// <see cref="ArgumentNullException"/> for <see langword="null"/> and
    /// <see cref="ArgumentException"/> when <paramref name="key"/> contains <c>'\0'</c>.
    /// </summary>
    public Criterion<TEntity> HasKey(string key) =>
        JsonPathGuard.HasKey<TEntity>(Shape, Ordinal, null, key, nameof(key));

    /// <summary>
    /// Tests whether any listed top-level key exists (PostgreSQL: <c>?|</c>).
    /// </summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="keys"/> or a key containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasKey(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAnyKey(params ReadOnlySpan<string> keys) =>
        JsonPathGuard.HasAnyKey<TEntity>(Shape, Ordinal, null, keys, nameof(keys));

    /// <summary>
    /// Tests whether all listed top-level keys exist (PostgreSQL: <c>?&amp;</c>).
    /// </summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="keys"/> or a key containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasKey(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAllKeys(params ReadOnlySpan<string> keys) =>
        JsonPathGuard.HasAllKeys<TEntity>(Shape, Ordinal, null, keys, nameof(keys));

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
