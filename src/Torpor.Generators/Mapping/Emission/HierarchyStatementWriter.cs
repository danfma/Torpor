using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the parameters of the <c>INSERT</c> and <c>UPDATE</c> of each concrete type, and the
/// column sets from which the runtime renders their SQL.
/// </summary>
internal sealed class HierarchyStatementWriter(
    CodeWriter code,
    HierarchyLayout layout,
    string contract
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string Sink = $"{TorporRuntime.ParameterSink} sink";

    private string RootType => layout.Map.EntityType;

    public void WriteBindInsert()
    {
        var parameters = $"{RootType} entity, {Sink}";

        var message = GeneratedSyntax.Literal(
            $"The {layout.Map.EntityDisplayName} is not of the type its type tag names."
        );

        code.Line(InheritDoc);
        code.Line(
            $"static void {contract}.BindInsert({parameters}) => InsertByTag(TagOf(entity), entity, sink);"
        );
        code.Line();
        code.Line(InheritDoc);
        code.Open($"static void {contract}.BindInsertFor(byte typeTag, {parameters})");
        code.Open("if (TagOf(entity) != typeTag)");
        code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
        code.Close();
        code.Line();
        code.Line("InsertByTag(typeTag, entity, sink);");
        code.Close();
        code.Line();
        code.Open($"private static void InsertByTag(byte typeTag, {parameters})");

        layout.WriteSwitchByTag(code, "typeTag", "typeTag", type =>
            $"{type.Method("BindInsert")}({type.Cast("entity")}, sink)"
        );

        code.Close();

        foreach (var type in layout.Types)
        {
            code.Line();
            code.Open(
                $"private static void {type.Method("BindInsert")}({type.EntityType} entity, {Sink})"
            );

            new EntityBodyWriter(code, type.Entity).WriteInsert(DiscriminatorOf(type));

            code.Close();
        }
    }

    public void WriteBindUpdate()
    {
        var rest =
            $"{TorporRuntime.ColumnSet} changes, {TorporRuntime.VersionWrite} version, {Sink}";

        code.Line(InheritDoc);
        code.Open($"static void {contract}.BindUpdate({RootType} entity, {rest})");

        if (!layout.Map.IsMutable)
        {
            var refusal = GeneratedSyntax.Literal(
                $"{layout.Map.EntityDisplayName} is mapped Mutable(false), so it is never updated."
            );

            code.Line($"throw new {GeneratedSyntax.NotSupportedException}({refusal});");
            code.Close();

            return;
        }

        code.Line("var typeTag = TagOf(entity);");
        code.Line();

        layout.WriteSwitchByTag(code, "typeTag", "typeTag", type =>
            $"{type.Method("BindUpdate")}({type.Cast("entity")}, changes, version, sink)"
        );

        code.Close();

        foreach (var type in layout.Types)
        {
            code.Line();
            code.Open(
                $"private static void {type.Method("BindUpdate")}({type.EntityType} entity, {rest})"
            );

            new EntityBodyWriter(code, type.Entity).WriteUpdate();

            code.Close();
        }
    }

    /// <summary>
    /// The columns each type may update, and the subtype columns its <c>INSERT</c> lists; the
    /// runtime adds the root's columns and the discriminator to every one.
    /// </summary>
    public void WriteColumnSets()
    {
        WriteColumnSet("UpdatableColumns", type =>
            layout.Map.IsMutable ? type.Entity.UpdatableColumns : []
        );

        code.Line();

        WriteColumnSet("InsertColumns", type =>
            type.Entity.Columns.Where(column => column.Ordinal > layout.DiscriminatorOrdinal)
        );
    }

    private void WriteColumnSet(
        string name,
        System.Func<HierarchyType, IEnumerable<BoundColumn>> columns
    )
    {
        foreach (var type in layout.Types)
        {
            var additions = string.Concat(
                columns(type).Select(column => $".With({column.Ordinal})")
            );

            code.Line(
                $"private static readonly {TorporRuntime.ColumnSet} {name}{type.Tag} = default({TorporRuntime.ColumnSet}){additions};"
            );
        }

        code.Line();
        code.Line(InheritDoc);
        code.Line($"static {TorporRuntime.ColumnSet} {contract}.{name}For(byte typeTag) =>");
        code.Line("    typeTag switch");
        code.Line("    {");

        foreach (var type in layout.Types)
        {
            code.Line($"        {type.Tag} => {name}{type.Tag},");
        }

        code.Line($"        _ => {layout.UnknownTag("typeTag")},");
        code.Line("    };");
    }

    private DiscriminatorBinding DiscriminatorOf(HierarchyType type) =>
        new(
            layout.DiscriminatorOrdinal,
            $"{layout.Discriminator.BindValue(type.DiscriminatorField)};"
        );
}
