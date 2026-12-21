using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated descriptor for a nested JSON object path (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public sealed class JsonObjectPath<TEntity>
    where TEntity : class
{
    private readonly string[] _path;

    private JsonObjectPath(EntityShape shape, int ordinal, string[] path, bool copy)
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);

        Shape = shape;
        Ordinal = ordinal;
        _path = copy ? JsonPathGuard.CopyPath(path) : JsonPathGuard.TakeOwnedPath(path);
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>
    /// Tests whether the nested object contains <paramref name="key"/> (PostgreSQL: <c>?</c>).
    /// Throws <see cref="ArgumentNullException"/> for <see langword="null"/> and
    /// <see cref="ArgumentException"/> when <paramref name="key"/> contains <c>'\0'</c>.
    /// </summary>
    public Criterion<TEntity> HasKey(string key) =>
        JsonPathGuard.HasKey<TEntity>(Shape, Ordinal, _path, key, nameof(key));

    /// <summary>Tests whether the nested object contains any listed key (PostgreSQL: <c>?|</c>).</summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="keys"/> or a key containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasKey(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAnyKey(params ReadOnlySpan<string> keys) =>
        JsonPathGuard.HasAnyKey<TEntity>(Shape, Ordinal, _path, keys, nameof(keys));

    /// <summary>Tests whether the nested object contains all listed keys (PostgreSQL: <c>?&amp;</c>).</summary>
    /// <remarks>
    /// A <see langword="null"/> element inside <paramref name="keys"/> or a key containing
    /// <c>'\0'</c> throws <see cref="ArgumentException"/> (unlike scalar
    /// <see cref="HasKey(string)"/>, which throws <see cref="ArgumentNullException"/> for a
    /// direct <see langword="null"/> parameter). Passing <c>(string[]?)null</c> to a
    /// <c>params ReadOnlySpan&lt;string&gt;</c> parameter converts to an empty span and renders
    /// <c>ARRAY[]::text[]</c>.
    /// </remarks>
    public Criterion<TEntity> HasAllKeys(params ReadOnlySpan<string> keys) =>
        JsonPathGuard.HasAllKeys<TEntity>(Shape, Ordinal, _path, keys, nameof(keys));

    /// <summary>
    /// Matches rows whose nested object contains raw JSON text <paramref name="rawJson"/>
    /// (PostgreSQL: <c>@&gt;</c>), bound as <c>jsonb</c>.
    /// </summary>
    public Criterion<TEntity> ContainsJson(string rawJson) =>
        JsonPathGuard.ContainsJson<TEntity>(Shape, Ordinal, _path, rawJson);

    /// <summary>Tests whether the path is SQL NULL, missing, or JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNull() => JsonPathGuard.IsNull<TEntity>(Shape, Ordinal, _path);

    /// <summary>Tests whether the path is present and not JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNotNull() =>
        JsonPathGuard.IsNotNull<TEntity>(Shape, Ordinal, _path);

    internal static JsonObjectPath<TEntity> Owned(
        EntityShape shape,
        int ordinal,
        string[] ownedPath
    ) => new(shape, ordinal, ownedPath, copy: false);

    /// <summary>Creates nested object-path metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonObjectPath<TEntity> Generated(
        EntityShape shape,
        int ordinal,
        string[] path
    ) => new(shape, ordinal, path, copy: true);
}
