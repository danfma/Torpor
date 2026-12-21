using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated descriptor for a string leaf inside a <c>jsonb</c> document (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public sealed class JsonTextPath<TEntity> : JsonScalarPath<TEntity, string>
    where TEntity : class
{
    private JsonTextPath(EntityShape shape, int ordinal, string[] path, bool copy)
        : base(shape, ordinal, path, null, static (value, sink) => sink.Add(value), copy) { }

    /// <summary>Matches a raw provider pattern against the extracted text.</summary>
    public Criterion<TEntity> Like(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return new JsonValueCriterion<TEntity, string>(
            Shape,
            Ordinal,
            Path,
            null,
            pattern,
            static (value, sink) => sink.Add(value),
            Sql.Syntax.Like.Of
        );
    }

    internal static JsonTextPath<TEntity> Owned(
        EntityShape shape,
        int ordinal,
        string[] ownedPath
    ) => new(shape, ordinal, ownedPath, copy: false);

    /// <summary>Creates text-path metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonTextPath<TEntity> Generated(EntityShape shape, int ordinal, string[] path) =>
        new(shape, ordinal, path, copy: true);
}
