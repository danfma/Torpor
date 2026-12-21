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

    private JsonObjectPath(EntityShape shape, int ordinal, string[] path)
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);

        Shape = shape;
        Ordinal = ordinal;
        _path = JsonPathGuard.CopyPath(path);
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Tests whether the nested object contains <paramref name="key"/> (PostgreSQL: <c>?</c>).</summary>
    public Criterion<TEntity> HasKey(string key)
    {
        JsonPathGuard.ValidateScalarKey(key, nameof(key));

        return new JsonHasKeyCriterion<TEntity>(Shape, Ordinal, _path, key);
    }

    /// <summary>Tests whether the nested object contains any listed key (PostgreSQL: <c>?|</c>).</summary>
    public Criterion<TEntity> HasAnyKey(params ReadOnlySpan<string> keys) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            _path,
            JsonPathGuard.CopyKeys(keys, nameof(keys)),
            all: false
        );

    /// <summary>Tests whether the nested object contains all listed keys (PostgreSQL: <c>?&amp;</c>).</summary>
    public Criterion<TEntity> HasAllKeys(params ReadOnlySpan<string> keys) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            _path,
            JsonPathGuard.CopyKeys(keys, nameof(keys)),
            all: true
        );

    /// <summary>
    /// Matches rows whose nested object contains raw JSON text <paramref name="rawJson"/>
    /// (PostgreSQL: <c>@&gt;</c>), bound as <c>jsonb</c>.
    /// </summary>
    public Criterion<TEntity> ContainsJson(string rawJson)
    {
        ArgumentNullException.ThrowIfNull(rawJson);

        return new JsonContainsCriterion<TEntity>(Shape, Ordinal, _path, rawJson);
    }

    /// <summary>Tests whether the path is SQL NULL, missing, or JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNull() =>
        new JsonNullCriterion<TEntity>(Shape, Ordinal, _path, asText: true, notNull: false);

    /// <summary>Tests whether the path is present and not JSON <c>null</c>.</summary>
    public Criterion<TEntity> IsNotNull() =>
        new JsonNullCriterion<TEntity>(Shape, Ordinal, _path, asText: true, notNull: true);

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
    ) => new(shape, ordinal, path);
}
