using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the body of <c>BindUpdate</c> for a mapping that is <c>Mutable(false)</c>, whose rows are
/// never updated (ADR-0032). The signature is the caller's.
/// </summary>
internal static class RefusedUpdateWriter
{
    public static void WriteBody(CodeWriter code, EntityMap map)
    {
        var refusal = GeneratedSyntax.Literal(
            $"{map.EntityDisplayName} is mapped Mutable(false), so it is never updated."
        );

        code.Line($"throw new {GeneratedSyntax.NotSupportedException}({refusal});");
    }
}
