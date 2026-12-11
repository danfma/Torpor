using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Emission;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// A column stored as a <c>jsonb</c> document through System.Text.Json metadata (ADR-0027): the
/// metadata expression as generated code names it, the document type without its nullability and
/// whether that type is a struct. The expression is read from syntax and never executed. The
/// provider value is the serialized text, written with the database type <c>jsonb</c>; the snapshot
/// keeps that text instead of the document the entity holds a reference to; no criteria descriptor
/// names the column; and the registry registers the document by its metadata.
/// </summary>
internal sealed record JsonbConversion(string Metadata, string Document, bool IsStruct)
    : ColumnConversion(Metadata, Document, "string")
{
    public override DomainRegistration Registration => DomainRegistration.None;

    public override bool SnapshotsFieldValue => false;

    public override bool AllowsCriteria => false;

    public override string? RegistrationStatement =>
        $"catalog.{(IsStruct ? "AddJsonbStructConversion" : "AddJsonbClassConversion")}({Metadata});";

    /// <summary>The document, deserialized through its metadata; the error names the table and the column.</summary>
    public override string ReadCall(string provided, string columnName, string table) =>
        $"{TorporRuntime.JsonbDocuments}.Deserialize({provided}, {Metadata}, {GeneratedSyntax.Literal(table + "." + columnName)})";

    public override string ToProviderCall(string value) =>
        $"{TorporRuntime.JsonbDocuments}.Serialize({value}, {Metadata})";

    public override string BindCall(string providerValue) =>
        $"sink.AddWithDatabaseType({providerValue}, {TorporRuntime.JsonbDocuments}.DatabaseType)";

    public override string BindNullCall() =>
        $"sink.AddNullWithDatabaseType({TorporRuntime.JsonbDocuments}.DatabaseType)";

    public override string SnapshotType(string fieldType) => "string?";

    /// <summary>
    /// The serialized text. The call that accepts null is used wherever the field can hold it, a
    /// non-nullable reference included, so capturing never throws: writing it does, with the message
    /// that names the column.
    /// </summary>
    public override string SnapshotCall(string value, NullHandling nulls) =>
        $"{TorporRuntime.JsonbDocuments}.{(nulls == NullHandling.None ? "Serialize" : "SerializeOrNull")}({value}, {Metadata})";
}
