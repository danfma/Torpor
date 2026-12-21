using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated <c>jsonb</c> document column descriptor (ADR-0037).</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TDocument">The non-null document type.</typeparam>
public class JsonColumn<TEntity, TDocument>
    where TEntity : class
    where TDocument : notnull
{
    private readonly Func<JsonTypeInfo<TDocument>> _typeInfoFactory;
    private JsonTypeInfo<TDocument>? _typeInfo;

    /// <summary>Initializes generated metadata against the persistence's cached shape.</summary>
    private protected JsonColumn(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo
    )
    {
        JsonPathGuard.ValidateDescriptor(shape, ordinal);
        ArgumentNullException.ThrowIfNull(typeInfo);

        Shape = shape;
        Ordinal = ordinal;
        _typeInfoFactory = typeInfo;
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the column as an unqualified hole of a native query.</summary>
    public MappedName Name => MappedName.Column(Shape, Ordinal);

    /// <summary>Gets the column as a hole of a native query, qualified by a table alias.</summary>
    /// <param name="alias">The plain SQL identifier alias.</param>
    /// <returns>The mapped name.</returns>
    public MappedName Of(string alias) => MappedName.Column(Shape, Ordinal, alias);

    /// <summary>
    /// Matches rows whose document contains <paramref name="document"/> (PostgreSQL: <c>@&gt;</c>),
    /// serialized immediately through the column's <see cref="JsonTypeInfo{T}"/>.
    /// </summary>
    public Criterion<TEntity> Contains(TDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var json = JsonbDocuments.Serialize(document, ResolveTypeInfo());

        return new JsonContainsCriterion<TEntity>(Shape, Ordinal, null, json);
    }

    /// <summary>
    /// Matches rows whose document contains raw JSON text <paramref name="rawJson"/> (PostgreSQL:
    /// <c>@&gt;</c>), bound as <c>jsonb</c>.
    /// </summary>
    public Criterion<TEntity> ContainsJson(string rawJson)
    {
        ArgumentNullException.ThrowIfNull(rawJson);

        return new JsonContainsCriterion<TEntity>(Shape, Ordinal, null, rawJson);
    }

    /// <summary>Tests SQL NULL on the document column.</summary>
    public Criterion<TEntity> IsNull() => new NullCriterion<TEntity>(Shape, Ordinal, false);

    /// <summary>Tests absence of SQL NULL on the document column.</summary>
    public Criterion<TEntity> IsNotNull() => new NullCriterion<TEntity>(Shape, Ordinal, true);

    private JsonTypeInfo<TDocument> ResolveTypeInfo()
    {
        var typeInfo = Volatile.Read(ref _typeInfo);

        if (typeInfo is not null)
        {
            return typeInfo;
        }

        typeInfo = _typeInfoFactory();
        ArgumentNullException.ThrowIfNull(typeInfo);
        Volatile.Write(ref _typeInfo, typeInfo);

        return typeInfo;
    }

    /// <summary>Creates metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static JsonColumn<TEntity, TDocument> Generated(
        EntityShape shape,
        int ordinal,
        Func<JsonTypeInfo<TDocument>> typeInfo
    ) => new(shape, ordinal, typeInfo);
}
