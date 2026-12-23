using System;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>Writes the C# that dispatches on the type tag of a hierarchy, one arm per concrete type.</summary>
internal sealed class TypeTagSwitchWriter(CodeWriter code, HierarchyLayout layout)
{
    /// <summary>The expression a <c>switch</c> over type tags ends with for a tag that names no type.</summary>
    public string UnknownTag(string parameter) =>
        $"throw new {GeneratedSyntax.ArgumentOutOfRangeException}({GeneratedSyntax.Literal(parameter)}, {parameter}, {GeneratedSyntax.Literal($"Not a type tag of {layout.Map.EntityDisplayName}.")})";

    /// <summary>
    /// Writes a member body that returns what <paramref name="call"/> gives for the concrete type
    /// that <paramref name="tag"/> names.
    /// </summary>
    public void WriteReturn(string tag, string parameter, Func<HierarchyType, string> call)
    {
        code.Open($"return {tag} switch");

        foreach (var type in layout.Types)
        {
            code.Line($"{type.Tag} => {call(type)},");
        }

        code.Line($"_ => {UnknownTag(parameter)},");
        code.Close(";");
    }

    /// <summary>Writes a <c>switch</c> statement that runs <paramref name="call"/> for the type of <paramref name="tag"/>.</summary>
    public void WriteSwitch(string tag, string parameter, Func<HierarchyType, string> call)
    {
        code.Open($"switch ({tag})");

        foreach (var type in layout.Types)
        {
            code.Open($"case {type.Tag}:");
            code.Line($"{call(type)};");
            code.Line("break;");
            code.Close();
        }

        code.Line("default:");
        code.Line($"    {UnknownTag(parameter)};");
        code.Close();
    }
}
