using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the column-array binding of each concrete type that supports it (ADR-0034, Section 3.3).
/// A hierarchy of one concrete type also answers the untagged members, which must agree.
/// </summary>
internal sealed class HierarchySliceWriter(CodeWriter code, HierarchyLayout layout, string contract)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string Arguments = "entities, tenant, parameters, binder";

    private string Parameters => UpdateSliceWriter.Parameters(layout.Map.EntityType);

    public void Write()
    {
        var supported = layout.Types.Where(type => type.Entity.SupportsUpdateSlices).ToList();

        if (supported.Count == 0)
        {
            return;
        }

        code.Line();

        if (layout.Types.Count == 1)
        {
            code.Line(InheritDoc);
            code.Line($"static bool {contract}.SupportsUpdateSlices => true;");
            code.Line();
            code.Line(InheritDoc);

            code.Line(
                $"static {TorporRuntime.ColumnSliceLease} {contract}.BindUpdateSlices({Parameters}) =>"
            );

            code.Line($"    {supported[0].Method("BindUpdateSlices")}({Arguments});");
            code.Line();
        }

        var tags = string.Join(" or ", supported.Select(type => $"{type.Tag}"));

        code.Line(InheritDoc);

        code.Line(
            $"static bool {contract}.SupportsUpdateSlicesFor(byte typeTag) => typeTag is {tags};"
        );

        code.Line();
        WriteDispatch(supported);

        foreach (var type in supported)
        {
            WriteSlicesOf(type);
        }
    }

    private void WriteDispatch(System.Collections.Generic.List<HierarchyType> supported)
    {
        var message = GeneratedSyntax.Literal(
            $"This type of {layout.Map.EntityDisplayName} has no column-array update."
        );

        code.Line(InheritDoc);

        code.Line(
            $"static {TorporRuntime.ColumnSliceLease} {contract}.BindUpdateSlicesFor(byte typeTag, {Parameters}) =>"
        );

        code.Line("    typeTag switch");
        code.Line("    {");

        foreach (var type in supported)
        {
            code.Line($"        {type.Tag} => {type.Method("BindUpdateSlices")}({Arguments}),");
        }

        code.Line($"        _ => throw new {GeneratedSyntax.NotSupportedException}({message}),");
        code.Line("    };");
    }

    private void WriteSlicesOf(HierarchyType type)
    {
        var message = GeneratedSyntax.Literal(
            $"An entity of another type is among those of {type.EntityName}."
        );

        code.Line();

        code.Open(
            $"private static {TorporRuntime.ColumnSliceLease} {type.Method("BindUpdateSlices")}({Parameters})"
        );

        new UpdateSliceWriter(code, type.Entity).Write(() =>
        {
            code.Open($"if (TagOf(entities[i]) != {type.Tag})");
            code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
            code.Close();
            code.Line();
            code.Line($"var entity = {type.Cast("entities[i]")};");
        });

        code.Close();
    }
}
