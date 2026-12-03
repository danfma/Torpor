using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>A field read from one column.</summary>
internal sealed class ScalarMemberWriter(MemberMap member) : IMemberWriter
{
    private const string Accessors = EntityMap.AccessorsClass;

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        var value = ColumnReadExpression.For(member.Columns[0], firstOrdinal, table);

        code.Line($"{Accessors}.{member.AccessorName}(entity) = {value};");
    }

    public void WriteVerification(CodeWriter code)
    {
        var description = GeneratedSyntax.Literal(member.Description);
        var probe = $"static () => {{ _ = {Accessors}.{member.AccessorName}(null!); }}";

        code.Line($"ProbeField(problems, {description}, {probe});");
    }

    public void WriteAccessors(CodeWriter code)
    {
        var signature = $"{member.AccessorName}({member.DeclaringType} entity)";

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line($"public static extern ref {member.FieldType} {signature};");
    }
}
