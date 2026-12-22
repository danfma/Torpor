using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes <c>Hydrate</c> and <c>Refresh</c> of a hierarchy: each reads the discriminator, then only
/// the columns of the one concrete type it names, never a sibling's.
/// </summary>
internal sealed class HierarchyReadWriter(
    CodeWriter code,
    HierarchyLayout layout,
    HierarchyDiscriminatorWriter discriminator,
    string contract
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string Arguments = $"{ReaderParameter}, {ColumnsParameter}";

    private static string Parameters =>
        $"{GeneratedSyntax.DataReader} {ReaderParameter}, TColumns {ColumnsParameter}";

    private static string Constraint => $"    where TColumns : struct, {TorporRuntime.ColumnMap}";

    private string RootType => layout.Map.EntityType;

    private string IdType => layout.Root.Identity.Map.FieldType;

    public void WriteHydrate()
    {
        code.Line(InheritDoc);
        code.Open($"static {RootType} {contract}.Hydrate<TColumns>({Parameters}, {IdType} id)");

        discriminator.WriteRead("null");

        foreach (var type in layout.Types)
        {
            code.Line();
            code.Open($"if (discriminator == {type.DiscriminatorField})");
            code.Line($"return {type.Method("Hydrate")}({Arguments}, id);");
            code.Close();
        }

        code.Line();
        code.Line($"throw {discriminator.WrongClass("null", "discriminator")};");
        code.Close();

        foreach (var type in layout.Types)
        {
            code.Line();

            code.Open([
                $"private static {type.EntityType} {type.Method("Hydrate")}<TColumns>({Parameters}, {IdType} id)",
                Constraint,
            ]);

            new EntityBodyWriter(code, type.Entity).WriteHydration(
                $"{AccessorsClass}.{type.Instantiate}()"
            );

            code.Close();
        }
    }

    public void WriteRefresh()
    {
        var identity = $"{AccessorsClass}.{layout.Root.Identity.Map.AccessorName}(target)";

        code.Line(InheritDoc);
        code.Open($"static void {contract}.Refresh<TColumns>({RootType} target, {Parameters})");
        code.Line("var typeTag = TagOf(target);");
        code.Line();
        code.Line($"VerifyDiscriminator({Arguments}, {identity}, typeTag, target.GetType());");
        code.Line();

        new TypeTagSwitchWriter(code, layout).WriteSwitch("typeTag", "typeTag", type =>
            $"{type.Method("Refresh")}({type.Cast("target")}, {Arguments})"
        );

        code.Close();

        foreach (var type in layout.Types)
        {
            code.Line();

            code.Open([
                $"private static void {type.Method("Refresh")}<TColumns>({type.EntityType} target, {Parameters})",
                Constraint,
            ]);

            new EntityBodyWriter(code, type.Entity).WriteRefresh(
                $"{AccessorsClass}.{type.Instantiate}()",
                "target"
            );

            code.Close();
        }
    }
}
