using System.Data.Common;
using System.Text.Json.Serialization.Metadata;
using Torpor.Mapping;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a struct document's nullable, registered with it by
/// <c>MappingCatalog.AddJsonbStructConversion</c>: NULL stays NULL, and binds as the typed NULL of
/// <c>jsonb</c>; any other value goes through the metadata, which never sees NULL.
/// </summary>
internal sealed class NullableJsonbStructConversion<T>(JsonTypeInfo<T> typeInfo)
    : ValueConversion<T?>
    where T : struct
{
    /// <summary>Gets the metadata this entry reads and writes through.</summary>
    public JsonTypeInfo<T> TypeInfo { get; } = typeInfo;

    public override string Registration => JsonbRegistration.Of<T>(TypeInfo);

    public override bool IsSameRegistrationAs(ValueConversion other) =>
        other is NullableJsonbStructConversion<T> same && ReferenceEquals(same.TypeInfo, TypeInfo);

    public override T? Read(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? default(T?)
            : JsonbDocuments.Deserialize(reader.GetString(ordinal), TypeInfo, TypeNames.Of<T>());

    public override void Bind(ParameterSink sink, T? value)
    {
        if (value is { } present)
        {
            sink.AddWithDatabaseType(
                JsonbDocuments.Serialize(present, TypeInfo),
                JsonbDocuments.DatabaseType
            );

            return;
        }

        BindNull(sink);
    }

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(JsonbDocuments.DatabaseType);
}
