using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the members of the runtime contract that handle the identifier. The key is one of the
/// root's columns, so a hierarchy writes them once.
/// </summary>
internal sealed class IdentityWriter(CodeWriter code, EmittedEntity entity, string contract)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private MemberMap Identity => entity.Identity.Map;

    /// <summary>Reads a scalar key directly, or assembles a component key from its physical ordinals.</summary>
    public void WriteReadId()
    {
        var parameters =
            $"{GeneratedSyntax.DataReader} {ReaderParameter}, TColumns {ColumnsParameter}";

        code.Line(InheritDoc);
        code.Open($"static {Identity.FieldType} {contract}.ReadId<TColumns>({parameters})");

        if (Identity.IsComponent)
        {
            code.Line($"var id = default({Identity.FieldType});");

            foreach (var column in entity.Identity.Columns)
            {
                var leaf = ColumnReadExpression.WriteOrdinalAndRead(
                    code,
                    column.Map,
                    column.Ordinal,
                    entity.Table
                );

                code.Line($"{AccessorsClass}.{Identity.AccessorOf(column.Map)}(ref id) = {leaf};");
            }

            code.Line("return id;");
            code.Close();

            return;
        }

        var key = entity.Identity.Columns.Single();

        var value = ColumnReadExpression.WriteOrdinalAndRead(
            code,
            key.Map,
            key.Ordinal,
            entity.Table
        );

        code.Line($"return {value};");
        code.Close();
    }

    public void WriteIdOf()
    {
        code.Line(InheritDoc);
        code.Open($"static {Identity.FieldType} {contract}.IdOf({entity.EntityType} entity)");
        code.Line($"return {AccessorsClass}.{Identity.AccessorName}(entity);");
        code.Close();
    }

    public void WriteBindId()
    {
        code.Line(InheritDoc);

        code.Open(
            $"static void {contract}.BindId({Identity.FieldType} id, {TorporRuntime.ParameterSink} sink)"
        );

        foreach (var key in entity.Identity.Columns)
        {
            var value = Identity.IsComponent
                ? $"{AccessorsClass}.{Identity.AccessorOf(key.Map)}(ref id)"
                : "id";

            ColumnBinding.Write(code, key.Map, value, key.Ordinal, entity.Table);
        }

        code.Close();
    }
}
