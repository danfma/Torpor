using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated descriptor for a string array or collection leaf inside a <c>jsonb</c> document (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public sealed class JsonStringArrayPath<TEntity>
    where TEntity : class
{
    private readonly string[] _path;

    private JsonStringArrayPath(EntityShape shape, int ordinal, string[] path)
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

    /// <summary>Tests whether the array contains <paramref name="value"/> (PostgreSQL: <c>?</c>).</summary>
    public Criterion<TEntity> HasElement(string value)
    {
        JsonPathGuard.ValidateScalarKey(value, nameof(value));

        return new JsonHasKeyCriterion<TEntity>(Shape, Ordinal, _path, value);
    }

    /// <summary>Tests whether the array contains any listed element (PostgreSQL: <c>?|</c>).</summary>
    public Criterion<TEntity> HasAnyElement(params ReadOnlySpan<string> values) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            _path,
            JsonPathGuard.CopyKeys(values, nameof(values)),
            all: false
        );

    /// <summary>Tests whether the array contains all listed elements (PostgreSQL: <c>?&amp;</c>).</summary>
    public Criterion<TEntity> HasAllElements(params ReadOnlySpan<string> values) =>
        new JsonHasKeysCriterion<TEntity>(
            Shape,
            Ordinal,
            _path,
            JsonPathGuard.CopyKeys(values, nameof(values)),
            all: true
        );

    /// <summary>
    /// Matches rows whose array contains raw JSON text <paramref name="rawJson"/>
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

    /// <summary>Creates string-array-path metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonStringArrayPath<TEntity> Generated(
        EntityShape shape,
        int ordinal,
        string[] path
    ) => new(shape, ordinal, path);
}
