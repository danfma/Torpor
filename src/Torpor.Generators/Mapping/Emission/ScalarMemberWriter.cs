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

    public void WriteCopyTo(CodeWriter code, string target) =>
        code.Line(
            $"{AccessorsClass}.{member.AccessorName}({target}) = {AccessorsClass}.{member.AccessorName}(entity);"
        );

    public IReadOnlyList<string> ColumnValues() =>
        [$"{AccessorsClass}.{member.AccessorName}(entity)"];

    public string SnapshotValue() =>
        member.Columns[0].SnapshotValue($"{AccessorsClass}.{member.AccessorName}(entity)");

    public string? SnapshotChanged(string snapshot) =>
        member
            .Columns[0]
            .SnapshotChanged($"{AccessorsClass}.{member.AccessorName}(entity)", snapshot);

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
