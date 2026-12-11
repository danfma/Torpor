using System.Data.Common;
using System.Text.Json.Serialization.Metadata;
using Torpor.Mapping;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a struct document, from <c>MappingCatalog.AddJsonbStructConversion</c> (ADR-0027),
/// claimed by the document type and the metadata instance. Its nullable has its own entry,
/// <see cref="NullableJsonbStructConversion{T}"/>.
/// </summary>
internal sealed class JsonbStructConversion<T>(JsonTypeInfo<T> typeInfo) : ValueConversion<T>
    where T : struct
{
    /// <summary>Gets the metadata this entry reads and writes through.</summary>
    public JsonTypeInfo<T> TypeInfo { get; } = typeInfo;

    public override string Registration => JsonbRegistration.Of<T>(TypeInfo);

    public override bool IsSameRegistrationAs(ValueConversion other) =>
        other is JsonbStructConversion<T> same && ReferenceEquals(same.TypeInfo, TypeInfo);

    public override T Read(DbDataReader reader, int ordinal) =>
        JsonbDocuments.Deserialize(reader.GetString(ordinal), TypeInfo, TypeNames.Of<T>());

    public override void Bind(ParameterSink sink, T value) =>
        sink.AddWithDatabaseType(
            JsonbDocuments.Serialize(value, TypeInfo),
            JsonbDocuments.DatabaseType
        );

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(JsonbDocuments.DatabaseType);
}
