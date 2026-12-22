using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes what relates the types of a hierarchy to their tags and discriminator values: the values
/// themselves, the tag of a runtime type and the check of a row's discriminator.
/// </summary>
internal sealed class HierarchyDiscriminatorWriter(
    CodeWriter code,
    HierarchyLayout layout,
    string contract
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private string RootType => layout.Map.EntityType;

    private string IdType => layout.Root.Identity.Map.FieldType;

    /// <summary>
    /// One field per concrete type. An enum's value goes through its storage converter, the same
    /// one that reads and binds it, so it is not a constant.
    /// </summary>
    public void WriteValues()
    {
        var discriminator = layout.Discriminator;

        foreach (var type in layout.Types)
        {
            var declaration = discriminator.Conversion is null
                ? $"const {discriminator.ProviderType} {type.DiscriminatorField} = {type.DiscriminatorLiteral}"
                : $"static readonly {discriminator.ProviderType} {type.DiscriminatorField} = {discriminator.ToProviderValue(type.DiscriminatorLiteral)}";

            code.Line($"private {declaration};");
        }
    }

    public void WriteTypeTags()
    {
        code.Line(InheritDoc);
        code.Line($"static int {contract}.ConcreteTypeCount => {layout.Types.Count};");
        code.Line();
        code.Line(InheritDoc);
        code.Line($"static byte {contract}.TypeTagOf({RootType} entity) => TagOf(entity);");
        code.Line();
        WriteTagOf();
        code.Line();
        WriteIsInstanceOfTag();
    }

    public void WriteVerifyTypeTag()
    {
        var parameters =
            $"{GeneratedSyntax.DataReader} {ReaderParameter}, TColumns {ColumnsParameter}, {IdType} id, byte expectedTag, global::System.Type expectedType";

        code.Line(InheritDoc);
        code.Line($"static void {contract}.VerifyTypeTag<TColumns>({parameters}) =>");

        code.Line(
            $"    VerifyDiscriminator({ReaderParameter}, {ColumnsParameter}, id, expectedTag, expectedType);"
        );

        code.Line();

        code.Open([
            $"private static void VerifyDiscriminator<TColumns>({parameters})",
            $"    where TColumns : struct, {TorporRuntime.ColumnMap}",
        ]);

        WriteRead("expectedType");

        code.Line();
        code.Line("var expected = expectedTag switch");
        code.Line("{");

        foreach (var type in layout.Types)
        {
            code.Line($"    {type.Tag} => {type.DiscriminatorField},");
        }

        code.Line($"    _ => {new TypeTagSwitchWriter(code, layout).UnknownTag("expectedTag")},");
        code.Line("};");
        code.Line();
        code.Open("if (discriminator != expected)");
        code.Line($"throw {WrongClass("expectedType", "discriminator")};");
        code.Close();
        code.Close();
    }

    /// <summary>
    /// Writes the read of the current row's discriminator into the local <c>discriminator</c>,
    /// refusing NULL with a <c>WrongClassException</c> that carries <paramref name="expectedType"/>.
    /// </summary>
    public void WriteRead(string expectedType)
    {
        var (ordinal, value) = ColumnReadExpression.WriteOrdinalAndReadProvider(
            code,
            layout.Discriminator,
            layout.DiscriminatorOrdinal
        );

        code.Line();
        code.Open($"if ({ReaderParameter}.IsDBNull({ordinal}))");
        code.Line($"throw {WrongClass(expectedType, "null")};");
        code.Close();
        code.Line();
        code.Line($"var discriminator = {value};");
    }

    /// <summary>The exception of a row whose discriminator names another class than expected.</summary>
    public string WrongClass(string expectedType, string discriminator) =>
        $"new {TorporRuntime.WrongClassException}(typeof({RootType}), {expectedType}, id, {discriminator})";

    /// <summary>
    /// The exact runtime type decides the tag, so an unmapped class is refused even when it derives
    /// from a mapped one.
    /// </summary>
    private void WriteTagOf()
    {
        var message = GeneratedSyntax.Literal(
            $"' is not a mapped type of the hierarchy of {layout.Map.EntityDisplayName}."
        );

        code.Open($"private static byte TagOf({RootType} entity)");
        code.Line("var type = entity.GetType();");

        foreach (var type in layout.Types)
        {
            code.Line();
            code.Open($"if (type == typeof({type.EntityType}))");
            code.Line($"return {type.Tag};");
            code.Close();
        }

        code.Line();

        code.Line(
            $"throw new {GeneratedSyntax.InvalidOperationException}(\"'\" + type.FullName + {message});"
        );

        code.Close();
    }

    private void WriteIsInstanceOfTag()
    {
        code.Line(InheritDoc);

        code.Line(
            $"static bool {contract}.IsInstanceOfTag({RootType} entity, byte expectedTag) =>"
        );

        code.Line("    expectedTag switch");
        code.Line("    {");

        foreach (var type in layout.Types)
        {
            code.Line($"        {type.Tag} => entity.GetType() == typeof({type.EntityType}),");
        }

        code.Line("        _ => false,");
        code.Line("    };");
    }
}
