using System.Collections.Generic;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// A column stored as a <c>jsonb</c> document through System.Text.Json metadata (ADR-0027): the
/// metadata expression as generated code names it, the document type without its nullability and
/// whether that type is a struct. The expression is read from syntax and never executed. The
/// provider value is the serialized text, written with the database type <c>jsonb</c>; the snapshot
/// keeps the serialized UTF-8 bytes instead of the document the entity holds a reference to; no
/// criteria descriptor names the column; and the registry registers the document by its metadata.
/// </summary>
internal sealed record JsonbConversion(string Metadata, string Document, bool IsStruct)
    : ColumnConversion(Metadata, Document, "string")
{
    /// <summary>The runtime calls of a document column; only this conversion writes them.</summary>
    private const string JsonbDocuments = "global::Torpor.Conversion.JsonbDocuments";

    private const string JsonbSnapshotType = "global::Torpor.Conversion.JsonbSnapshot";

    public override DomainRegistration Registration => DomainRegistration.None;

    public override bool AllowsCriteria => false;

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
