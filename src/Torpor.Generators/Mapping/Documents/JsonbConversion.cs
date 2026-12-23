using System.Collections.Generic;
using Torpor.Generators.Emission;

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
    JsonbSchema? Schema = null
) : ColumnConversion(Metadata, Document, "string")
{
    /// <summary>The runtime calls of a document column; only this conversion writes them.</summary>
    private const string JsonbDocuments = "global::Torpor.Conversion.JsonbDocuments";

    private const string JsonbSnapshotType = "global::Torpor.Conversion.JsonbSnapshot";

    public override DomainRegistration Registration => DomainRegistration.None;

    public override bool AllowsCriteria => true;

    public override CriteriaDescriptor? CriteriaDescriptor => Mapping.CriteriaDescriptor.JsonColumn;

    public bool AllExposedTypesArePublic => Schema?.AllExposedTypesArePublic ?? true;

    /// <summary>
    /// Every document is read from text, so SQL NULL in a non-nullable member is refused naming the
    /// column; it matters for a struct document, whose field type alone would not refuse it (a
    /// class document is refused already by its non-nullable reference handling).
    /// </summary>
    public override bool RefusesNullBeforeRead => true;

    public override string SnapshotType => JsonbSnapshotType;

    public override string? DatabaseTypeExpression => $"{JsonbDocuments}.DatabaseType";

    public override string? NonComparabilityReason(string criteriaType, string columnName) =>
        $"it is a jsonb document; query nested paths with {criteriaType}.{columnName} in criteria or a hand-written repository method";

    /// <summary>The document by its metadata, once per metadata whatever the column.</summary>
    public override IEnumerable<string> RegistrationStatements(MappedTable table, string column) =>
        [
            $"catalog.{(IsStruct ? "AddJsonbStructConversion" : "AddJsonbClassConversion")}({Metadata});",
        ];

    /// <summary>The document, deserialized through its metadata; the error names the table and the column.</summary>
    public override string ReadCall(
        string provided,
        string columnName,
        string table,
        string fromProvider
    ) =>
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
