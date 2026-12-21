using System.Collections.Generic;
using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// A column stored as a <c>jsonb</c> document through System.Text.Json metadata (ADR-0027) with an
/// equatable compile-time wire schema for typed criteria descriptors (ADR-0037). The metadata
/// expression is read from syntax and never executed.
/// </summary>
internal sealed record JsonbConversion(
    string Metadata,
    string Document,
    bool IsStruct,
    JsonbSchema? Schema = null,
    bool AllExposedTypesArePublic = true
) : ColumnConversion(Metadata, Document, "string")
{
    /// <summary>The runtime calls of a document column; only this conversion writes them.</summary>
    private const string JsonbDocuments = "global::Torpor.Conversion.JsonbDocuments";

    private const string JsonbSnapshotType = "global::Torpor.Conversion.JsonbSnapshot";

    public override DomainRegistration Registration => DomainRegistration.None;

    public override bool AllowsCriteria => true;

    /// <summary>
    /// Every document is read from text, so SQL NULL in a non-nullable member is refused naming the
    /// column; it matters for a struct document, whose field type alone would not refuse it (a
    /// class document is refused already by its non-nullable reference handling).
    /// </summary>
    public override bool RefusesNullBeforeRead => true;

    public override string SnapshotType => JsonbSnapshotType;

    public override string? DatabaseTypeExpression => $"{JsonbDocuments}.DatabaseType";

    /// <summary>The document by its metadata, once per metadata whatever the column.</summary>
    public override IEnumerable<string> RegistrationStatements(MappedTable table, string column) =>
        [
            $"catalog.{(IsStruct ? "AddJsonbStructConversion" : "AddJsonbClassConversion")}({Metadata});",
        ];

    /// <summary>The document, deserialized through its metadata; the error names the table and the column.</summary>
    public override string ReadCall(string provided, string columnName, string table) =>
        $"{JsonbDocuments}.Deserialize({provided}, {Metadata}, {GeneratedSyntax.Literal(table + "." + columnName)})";

    public override string ToProviderCall(string value) =>
        $"{JsonbDocuments}.Serialize({value}, {Metadata})";

    public override string BindCall(string providerValue) =>
        $"sink.AddWithDatabaseType({providerValue}, {JsonbDocuments}.DatabaseType)";

    public override string BindNullCall() =>
        $"sink.AddNullWithDatabaseType({JsonbDocuments}.DatabaseType)";

    /// <summary>
    /// The captured UTF-8 bytes. The call that accepts null is used wherever the field can hold it,
    /// a non-nullable reference included, so capturing never throws: writing it does, with the
    /// message that names the column.
    /// </summary>
    public override string SnapshotCall(string value, NullHandling nulls) =>
        $"{JsonbDocuments}.{(nulls == NullHandling.None ? "Capture" : "CaptureOrNull")}({value}, {Metadata})";

    /// <summary>
    /// Compares the document against the captured UTF-8 bytes using a pooled per-thread writer so
    /// dirty checking allocates nothing for unchanged documents.
    /// </summary>
    public override string? SnapshotChangedCall(
        string value,
        string snapshot,
        NullHandling nulls
    ) =>
        $"!{JsonbDocuments}.{(nulls == NullHandling.None ? "Matches" : "MatchesOrNull")}({value}, {Metadata}, {snapshot})";
}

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
