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

    /// <summary>
    /// Tests whether the array contains <paramref name="value"/> (PostgreSQL: <c>?</c>). Throws
    /// <see cref="ArgumentNullException"/> for <see langword="null"/> and
    /// <see cref="ArgumentException"/> when <paramref name="value"/> contains <c>'\0'</c>.
    /// </summary>
    public Criterion<TEntity> HasElement(string value) =>
        JsonPathGuard.HasKey<TEntity>(Shape, Ordinal, null, value, nameof(value));

    /// <summary>
    /// Tests whether the array contains any listed element (PostgreSQL: <c>?|</c>).
    /// </summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="values"/> or a value containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasElement(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAnyElement(params ReadOnlySpan<string> values) =>
        JsonPathGuard.HasAnyKey<TEntity>(Shape, Ordinal, null, values, nameof(values));

    /// <summary>
    /// Tests whether the array contains all listed elements (PostgreSQL: <c>?&amp;</c>).
    /// </summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="values"/> or a value containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasElement(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAllElements(params ReadOnlySpan<string> values) =>
        JsonPathGuard.HasAllKeys<TEntity>(Shape, Ordinal, null, values, nameof(values));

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
