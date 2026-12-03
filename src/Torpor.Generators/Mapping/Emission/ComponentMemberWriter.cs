using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>A value-object struct read from several columns into a local, then assigned.</summary>
internal sealed class ComponentMemberWriter(MemberMap member) : IMemberWriter
{
    private const string Accessors = EntityMap.AccessorsClass;

    private readonly ScalarMemberWriter _owner = new(member);

    private string Local => "component" + member.Name;

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        code.Line($"var {Local} = default({member.FieldType});");

        foreach (var (column, index) in member.Columns.Select((column, index) => (column, index)))
        {
            var value = ColumnReadExpression.For(column, firstOrdinal + index, table);

            code.Line($"{Accessors}.{member.AccessorOf(column)}(ref {Local}) = {value};");
        }

        code.Line($"{Accessors}.{member.AccessorName}(entity) = {Local};");
    }

    public void WriteVerification(CodeWriter code)
    {
        _owner.WriteVerification(code);

        foreach (var column in member.Columns)
        {
            var description = GeneratedSyntax.Literal(member.DescriptionOf(column));

            // Struct accessors take the value by ref, so the probe uses a default instance.
            var probe =
                $"static () => {{ var probe = default({member.FieldType}); "
                + $"_ = {Accessors}.{member.AccessorOf(column)}(ref probe); }}";

            code.Line($"ProbeField(problems, {description}, {probe});");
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
