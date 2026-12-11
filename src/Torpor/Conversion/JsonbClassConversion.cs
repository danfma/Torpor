using System.Data.Common;
using System.Text.Json.Serialization.Metadata;
using Torpor.Mapping;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a class document, from <c>MappingCatalog.AddJsonbClassConversion</c> (ADR-0027): it
/// reads the column as text and deserializes it through the metadata, and binds the serialized text
/// as <c>jsonb</c>. It is claimed by the document type and the metadata instance, so the mappings that
/// share one metadata instance make one claim. The caller asks for NULL first, as for every
/// reference type.
/// </summary>
internal sealed class JsonbClassConversion<T>(JsonTypeInfo<T> typeInfo) : ValueConversion<T>
    where T : class
{
    /// <summary>Gets the metadata this entry reads and writes through.</summary>
    public JsonTypeInfo<T> TypeInfo { get; } = typeInfo;

    public override string Registration => JsonbRegistration.Of<T>(TypeInfo);

    public override bool IsSameRegistrationAs(ValueConversion other) =>
        other is JsonbClassConversion<T> same && ReferenceEquals(same.TypeInfo, TypeInfo);

    public override T Read(DbDataReader reader, int ordinal) =>
        JsonbDocuments.Deserialize(reader.GetString(ordinal), TypeInfo, TypeNames.Of<T>());

    public override void Bind(ParameterSink sink, T value)
    {
        if (value is null)
        {
            BindNull(sink);

            return;
        }

        sink.AddWithDatabaseType(
            JsonbDocuments.Serialize(value, TypeInfo),
            JsonbDocuments.DatabaseType
        );
    }

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(JsonbDocuments.DatabaseType);
}
