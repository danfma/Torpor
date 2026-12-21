using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>A value-object struct read from several columns into a local, then assigned.</summary>
internal sealed class ComponentMemberWriter(MemberMap member) : IMemberWriter
{
    private readonly ScalarMemberWriter _owner = new(member);

    private string Local => "component" + member.Name;

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        code.Line($"var {Local} = default({member.FieldType});");

        foreach (var (column, index) in member.Columns.Select((column, index) => (column, index)))
        {
            var value = ColumnReadExpression.WriteOrdinalAndRead(
                code,
                column,
                firstOrdinal + index,
                table
            );

            code.Line($"{AccessorsClass}.{member.AccessorOf(column)}(ref {Local}) = {value};");
        }

        code.Line($"{AccessorsClass}.{member.AccessorName}(entity) = {Local};");
    }

    public void WriteCopyTo(CodeWriter code, string target) =>
        code.Line(
            $"{AccessorsClass}.{member.AccessorName}({target}) = {AccessorsClass}.{member.AccessorName}(entity);"
        );

    /// <summary>
    /// Each field is read through a <c>ref</c> to the entity's struct field, so binding copies
    /// nothing but the column value.
    /// </summary>
    public IReadOnlyList<string> ColumnValues() =>
        member
            .Columns.Select(column =>
                $"{AccessorsClass}.{member.AccessorOf(column)}(ref {AccessorsClass}.{member.AccessorName}(entity))"
            )
            .ToList();

    /// <summary>The whole struct: its leaves are never JSON documents (TORP0120), so the snapshot keeps the value.</summary>
    public string SnapshotValue() => $"{AccessorsClass}.{member.AccessorName}(entity)";

    public string? SnapshotChanged(string snapshot) => null;

    public void WriteVerification(CodeWriter code)
    {
        _owner.WriteVerification(code);

        foreach (var column in member.Columns)
        {
            var description = GeneratedSyntax.Literal(member.DescriptionOf(column));

            // Struct accessors take the value by ref, so the probe uses a default instance.
            var probe =
                $"static () => {{ var probe = default({member.FieldType}); "
                + $"_ = {AccessorsClass}.{member.AccessorOf(column)}(ref probe); }}";

            code.Line($"{ProbeField}(problems, {description}, {probe});");
        }
    }

    public void WriteAccessors(CodeWriter code)
    {
        _owner.WriteAccessors(code);

        foreach (var column in member.Columns)
        {
            var columnSignature = $"{member.AccessorOf(column)}(ref {member.FieldType} component)";

            code.Line();
            code.Line(GeneratedSyntax.FieldAccessorAttribute(column.FieldName));
            code.Line($"public static extern ref {column.FieldType} {columnSignature};");
        }
    }
}
