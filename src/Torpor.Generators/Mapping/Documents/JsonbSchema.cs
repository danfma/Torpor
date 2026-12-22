using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>Neutral scalar cast kinds matching <c>Torpor.Sql.Syntax.JsonScalarType</c>.</summary>
internal enum JsonScalarKind
{
    Int16,
    Int32,
    Int64,
    Decimal,
    Float32,
    Float64,
    Boolean,
    Guid,
    DateTimeOffset,
    DateTime,
    DateOnly,
    TimeOnly,
}

/// <summary>Root descriptor shape of a mapped <c>jsonb</c> column.</summary>
internal enum JsonRootKind
{
    Opaque,
    Object,
    StringArray,
    StringDictionary,
}

/// <summary>Equatable compile-time wire schema extracted for a mapped <c>jsonb</c> column.</summary>
internal sealed record JsonbSchema(
    JsonRootKind RootKind,
    JsonObjectShape? RootObject,
    JsonNodeShape? DictionaryEntry,
    bool AllExposedTypesArePublic
)
{
    public static JsonbSchema Opaque(bool isDocumentPublic) =>
        new(JsonRootKind.Opaque, null, null, isDocumentPublic);
}

/// <summary>Equatable wire shape of a node inside a <c>jsonb</c> document.</summary>
internal abstract record JsonNodeShape;

internal sealed record JsonTextShape : JsonNodeShape
{
    public static JsonTextShape Instance { get; } = new();
}

internal sealed record JsonScalarShape(string ValueType, JsonScalarKind ScalarKind, string BindType)
    : JsonNodeShape;

internal sealed record JsonEnumMember(string MemberName, string WireName);

internal sealed record JsonStringEnumShape(string EnumType, EquatableArray<JsonEnumMember> Members)
    : JsonNodeShape;

internal sealed record JsonStringArrayShape : JsonNodeShape
{
    public static JsonStringArrayShape Instance { get; } = new();
}

internal sealed record JsonDictionaryShape(JsonNodeShape Entry) : JsonNodeShape;

internal sealed record JsonMemberShape(string MemberName, string WireName, JsonNodeShape Shape);

internal sealed record JsonObjectShape(
    string ClrTypeIdentity,
    EquatableArray<JsonMemberShape> Members
) : JsonNodeShape;
