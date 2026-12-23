using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// An enum stored by the name of its members, as text or as a native database enum: the converter
/// switches over the computed names and refuses a name no member has.
/// </summary>
internal abstract record LabeledEnumStorage(
    string EnumType,
    string EnumDisplay,
    EquatableArray<EnumMemberMap> Members,
    string ConverterNamespace
) : EnumStorage(EnumType, EnumDisplay, Members, ConverterNamespace)
{
    public sealed override string ProviderType => "string";

    /// <summary>The stored names in declaration order.</summary>
    public string[] Labels => [.. Members.Select(member => member.StoredName!)];

    /// <summary>The stored names as a storage key holds them: escaped and joined.</summary>
    protected string LabelsKey => string.Join(",", Labels.Select(KeyEscaped));

    protected sealed override bool Accepts(long value) =>
        Members.Any(member => member.Value == value);

    protected sealed override string UndeclaredPhrase(string enumName) =>
        $"is not a declared member of {enumName}";

    protected sealed override void WriteConversions(CodeWriter code)
    {
        WriteToProvider(code);
        code.Line();
        code.Line("/// <inheritdoc />");
        code.Line($"public static {EnumType} FromProvider(string value) =>");

        code.Line(
            $"    TryRead(value, out var member) ? member : throw {Failure($"'{{value}}' is not a member of {Interpolated(EnumDisplay)}")};"
        );

        code.Line();
        WriteFromProviderOrThrow(code);
        code.Line();
        WriteTryRead(code);
    }

    private void WriteToProvider(CodeWriter code)
    {
        code.Line("/// <inheritdoc />");
        code.Line($"public static string ToProvider({EnumType} value) =>");
        code.Line("    value switch");
        code.Line("    {");

        foreach (var member in Members)
        {
            code.Line(
                $"        {EnumType}.{GeneratedSyntax.Identifier(member.Name)} => {GeneratedSyntax.Literal(member.StoredName!)},"
            );
        }

        code.Line(
            $"        _ => throw {Failure($"{{value}} {UndeclaredPhrase(Interpolated(EnumDisplay))}")},"
        );

        code.Line("    };");
    }

    private void WriteFromProviderOrThrow(CodeWriter code)
    {
        code.Line(
            "/// <summary>Reads a stored value, naming the column and the table when it is not a declared one.</summary>"
        );

        code.Open(
            $"public static {EnumType} FromProviderOrThrow(string value, string column, string table)"
        );

        code.Open("if (TryRead(value, out var member))");
        code.Line("return member;");
        code.Close();
        code.Line();

        code.Line(
            $"throw {Failure($"Column {{column}} of {{table}} holds '{{value}}', which is not a member of {Interpolated(EnumDisplay)}")};"
        );

        code.Close();
    }

    private void WriteTryRead(CodeWriter code)
    {
        code.Open($"private static bool TryRead(string value, out {EnumType} member)");
        code.Open("switch (value)");

        foreach (var stored in Members)
        {
            code.Line($"case {GeneratedSyntax.Literal(stored.StoredName!)}:");
            code.Line($"    member = {EnumType}.{GeneratedSyntax.Identifier(stored.Name)};");
            code.Line();
            code.Line("    return true;");
        }

        code.Line("default:");
        code.Line("    member = default;");
        code.Line();
        code.Line("    return false;");
        code.Close();
        code.Close();
    }
}
