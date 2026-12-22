using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the snapshot of a hierarchy, <c>Capture</c> and <c>Changes</c>. One struct holds the type
/// tag and the members of every type; each type fills and compares only its own.
/// </summary>
internal sealed class HierarchyDirtyCheckWriter(
    CodeWriter code,
    HierarchyLayout layout,
    string contract
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private string RootType => layout.Map.EntityType;

    private string SnapshotType => layout.Map.SnapshotType;

    private TypeTagSwitchWriter Switch => new(code, layout);

    public void WriteSnapshot()
    {
        if (!layout.Map.IsMutable)
        {
            SnapshotWriter.WriteEmpty(code, layout.Map);

            return;
        }

        // Parameters are numbered: a property that starts with no letter of another case, as the
        // generated ones do, would otherwise share its parameter's name and be assigned to itself.
        var fields = layout
            .Members.Select(member => (member.Map.SnapshotType, member.Map.Name))
            .Prepend(("byte", layout.TypeTagProperty))
            .Select((field, index) => new SnapshotField(field.Item1, field.Item2, $"value{index}"))
            .ToList();

        SnapshotWriter.Write(code, layout.Map, fields);
    }

    public void WriteCapture()
    {
        code.Line(InheritDoc);

        if (!layout.Map.IsMutable)
        {
            code.Line($"static {SnapshotType} {contract}.Capture({RootType} entity) => default;");

            return;
        }

        code.Open($"static {SnapshotType} {contract}.Capture({RootType} entity)");
        code.Line("var typeTag = TagOf(entity);");
        code.Line();

        Switch.WriteReturn("typeTag", "typeTag", type =>
            $"{type.Method("Capture")}({type.Cast("entity")})"
        );

        code.Close();

        foreach (var type in layout.Types)
        {
            WriteCaptureOf(type);
        }
    }

    public void WriteChanges()
    {
        var parameters = $"{RootType} entity, in {SnapshotType} snapshot";

        code.Line(InheritDoc);

        if (!layout.Map.IsMutable)
        {
            code.Line(
                $"static {TorporRuntime.ColumnSet} {contract}.Changes({parameters}) => default;"
            );

            return;
        }

        var message = GeneratedSyntax.Literal(
            $"The snapshot of this {layout.Map.EntityDisplayName} was taken of another type."
        );

        code.Open($"static {TorporRuntime.ColumnSet} {contract}.Changes({parameters})");
        code.Line("var typeTag = TagOf(entity);");
        code.Line();
        code.Open($"if (typeTag != snapshot.{layout.TypeTagProperty})");
        code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
        code.Close();
        code.Line();

        Switch.WriteReturn("typeTag", "typeTag", type =>
            $"{type.Method("Changes")}({type.Cast("entity")}, in snapshot)"
        );

        code.Close();

        foreach (var type in layout.Types)
        {
            code.Line();

            code.Open(
                $"private static {TorporRuntime.ColumnSet} {type.Method("Changes")}({type.EntityType} entity, in {SnapshotType} snapshot)"
            );

            new EntityBodyWriter(code, type.Entity).WriteChanges();

            code.Close();
        }
    }

    /// <summary>The members of the other types take their default, which nothing compares.</summary>
    private void WriteCaptureOf(HierarchyType type)
    {
        var own = type.Entity.Members.ToDictionary(member => member.FirstOrdinal);

        var arguments = layout
            .Members.Select(member =>
                own.TryGetValue(member.FirstOrdinal, out var mine)
                    ? mine.Writer.SnapshotValue()
                    : "default!"
            )
            .Prepend($"{type.Tag}");

        code.Line();

        code.Open(
            $"private static {SnapshotType} {type.Method("Capture")}({type.EntityType} entity)"
        );

        code.Line($"return new {SnapshotType}({string.Join(", ", arguments)});");
        code.Close();
    }
}
