using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>Writes the <c>&lt;Stem&gt;Snapshot</c> struct a persistence compares at flush.</summary>
internal static class SnapshotWriter
{
    public static void Write(CodeWriter code, EntityMap map, IReadOnlyList<SnapshotField> fields)
    {
        var parameters = string.Join(
            ", ",
            fields.Select(field => $"{field.Type} {field.Parameter}")
        );

        code.Line(
            $"/// <summary>State of <see cref=\"{map.EntityType}\"/> as loaded, for dirty checking.</summary>"
        );

        code.Line(GeneratedSyntax.Attribute);
        code.Open($"internal readonly struct {map.SnapshotType}");
        code.Open($"public {map.SnapshotType}({parameters})");

        foreach (var field in fields)
        {
            code.Line($"{field.Name} = {field.Parameter};");
        }

        code.Close();

        foreach (var field in fields)
        {
            code.Line();
            code.Line($"public {field.Type} {field.Name} {{ get; }}");
        }

        code.Close();
    }

    /// <summary>
    /// The snapshot of an immutable entity (ADR-0032, Decision 7): empty, since every instance is
    /// read-only and none is ever compared. The session never allocates an array of it.
    /// </summary>
    public static void WriteEmpty(CodeWriter code, EntityMap map)
    {
        code.Line(
            $"/// <summary>Empty: <see cref=\"{map.EntityType}\"/> is mapped <c>Mutable(false)</c>, so no state of it is kept for dirty checking.</summary>"
        );

        code.Line(GeneratedSyntax.Attribute);
        code.Line($"internal readonly struct {map.SnapshotType} {{ }}");
    }
}

/// <summary>One property of a snapshot struct and the constructor parameter that sets it.</summary>
internal sealed record SnapshotField(string Type, string Name, string Parameter)
{
    /// <summary>The field of a flat mapping's member, whose parameter is its name in camel case.</summary>
    public static SnapshotField Of(MemberMap member) =>
        new(
            member.SnapshotType,
            member.Name,
            "@" + char.ToLowerInvariant(member.Name[0]) + member.Name.Substring(1)
        );
}
