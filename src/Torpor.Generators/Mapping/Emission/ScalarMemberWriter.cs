using System.Collections.Generic;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>A field read from one column.</summary>
internal sealed class ScalarMemberWriter(MemberMap member) : IMemberWriter
{
    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        var value = ColumnReadExpression.WriteOrdinalAndRead(
            code,
            member.Columns[0],
            firstOrdinal,
            table
        );

        code.Line($"{AccessorsClass}.{member.AccessorName}(entity) = {value};");
    }

    public IReadOnlyList<string> ColumnValues() =>
        [$"{AccessorsClass}.{member.AccessorName}(entity)"];

    public string SnapshotValue() =>
        member.Columns[0].Jsonb is { } storage
            ? JsonSnapshot(storage)
            : $"{AccessorsClass}.{member.AccessorName}(entity)";

    /// <summary>
    /// The serialized text of a JSON document (ADR-0027, Decision 6). The call that accepts null is
    /// used wherever the field can hold it, a non-nullable reference included, so capturing never
    /// throws: writing it does, with the message that names the column.
    /// </summary>
    private string JsonSnapshot(JsonbStorage storage)
    {
        var column = member.Columns[0];
        var value = $"{AccessorsClass}.{member.AccessorName}(entity)";
        var call = column.NullHandling == NullHandling.None ? "Serialize" : "SerializeOrNull";

        return $"{TorporRuntime.JsonbDocuments}.{call}({value}, {storage.Metadata})";
    }

    public void WriteVerification(CodeWriter code)
    {
        var description = GeneratedSyntax.Literal(member.Description);
        var probe = $"static () => {{ _ = {AccessorsClass}.{member.AccessorName}(null!); }}";

        code.Line($"{ProbeField}(problems, {description}, {probe});");
    }

    public void WriteAccessors(CodeWriter code)
    {
        var signature = $"{member.AccessorName}({member.DeclaringType} entity)";

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line($"public static extern ref {member.FieldType} {signature};");
    }
}
