using System.Text.Json.Serialization.Metadata;

namespace Torpor.Mapping;

/// <summary>
/// Stores a member as a PostgreSQL <c>jsonb</c> document, serialized only through System.Text.Json
/// source-generated metadata (ADR-0027). Like the rest of the mapping DSL these methods are read by
/// the generator and never run. They exist as extensions because an instance method on
/// <see cref="ColumnMapping{TField}"/> would warn on a nullable reference field, whose metadata is
/// that of the non-nullable type.
/// </summary>
/// <remarks>
/// The metadata is an accessible static member, or <c>Context.Default.Member</c> of a
/// <c>JsonSerializerContext</c>; the generator never runs it. Valid on <c>Property</c> and
/// <c>Field</c> members; not with <c>ConvertedBy</c> or an enum storage, on an identifier, a tenant,
/// a component field, or a type the driver or Torpor already binds as a value: a provider type,
/// <see cref="object"/>, an enum or a collection of a provider type (TORP0120). A metadata
/// expression the generator cannot read, or a context generated code cannot see, is TORP0121.
/// </remarks>
public static class JsonbColumnMapping
{
    /// <summary>
    /// Stores the member as <c>jsonb</c>. A reference field may be nullable: NULL stays NULL, and the
    /// metadata is that of the document type.
    /// </summary>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeInfo">The metadata of the document, as a static member or a context member.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TDocument> AsJsonb<TDocument>(
        this ColumnMapping<TDocument> column,
        JsonTypeInfo<TDocument> typeInfo
    ) => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable struct member as <c>jsonb</c>: NULL stays NULL.</summary>
    /// <typeparam name="TDocument">The struct document type.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeInfo">The metadata of the document, as a static member or a context member.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TDocument?> AsJsonb<TDocument>(
        this ColumnMapping<TDocument?> column,
        JsonTypeInfo<TDocument> typeInfo
    )
        where TDocument : struct => throw MappingIsCompiled.Error();
}
