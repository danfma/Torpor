using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the <c>EntityShape</c> and the column definitions of one persistence class, over the columns
/// its caller passes in shape order. The table-level facts (key, version, tenant, mutability) are the
/// mapping's own, which in a hierarchy is the root's.
/// </summary>
internal sealed class ShapeWriter(CodeWriter code, EntityMap map)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string ColumnDefinitionList =
        $"global::System.Collections.Generic.IReadOnlyList<{TorporRuntime.ColumnDefinition}>";

    /// <summary>The named argument that tells the shape its version is set by the database; empty otherwise.</summary>
    private string GeneratedFlag =>
        map.Version is { IsGeneratedVersion: true } ? ", versionGenerated: true" : "";

    /// <summary>The <c>Shape</c>, <c>CriteriaShape</c> and <c>ColumnDefinitions</c> properties over the fields.</summary>
    public void WriteProperties(string contract)
    {
        code.Line(InheritDoc);
        code.Line($"static {TorporRuntime.EntityShape} {contract}.Shape => {CachedShape};");
        code.Line($"internal static {TorporRuntime.EntityShape} CriteriaShape => {CachedShape};");
        code.Line();
        code.Line(InheritDoc);

        code.Line(
            $"static {ColumnDefinitionList} {contract}.ColumnDefinitions => {CachedColumnDefinitions};"
        );
    }

    /// <summary>
    /// Writes the cached shape. <paramref name="hierarchyArguments"/> are the named arguments that
    /// make it the shape of a table-per-hierarchy mapping (ADR-0034, Section 3.1), and
    /// <see langword="null"/> for a flat one.
    /// </summary>
    public void WriteShapeField(
        IReadOnlyList<MappedColumn> shapeColumns,
        string? hierarchyArguments
    )
    {
        var columns = string.Join(
            ", ",
            shapeColumns.Select(column => GeneratedSyntax.Literal(column.ColumnName))
        );

        var key = string.Join(
            ", ",
            map.Identity.Columns.Select(column => GeneratedSyntax.Literal(column.ColumnName))
        );

        code.Line($"private static readonly {TorporRuntime.EntityShape} {CachedShape} =");
        code.Line($"    {TorporRuntime.EntityShape}.Create(");
        code.Line($"        {TableNameExpression()},");
        code.Line($"        new string[] {{ {columns} }},");

        if (!map.IsMutable || hierarchyArguments is not null)
        {
            WriteFullShapeArguments(key, hierarchyArguments);

            return;
        }

        if (map.Tenant is { } tenant)
        {
            var versionColumn = map.Version is { } mappedVersion
                ? GeneratedSyntax.Literal(mappedVersion.Columns[0].ColumnName)
                : "null";

            code.Line(
                $"        new string[] {{ {key} }}, {versionColumn}, {GeneratedSyntax.Literal(tenant.Columns[0].ColumnName)}, typeof(global::System.Guid){GeneratedFlag});"
            );

            return;
        }

        if (map.Version is { IsGeneratedVersion: true } generated)
        {
            // Named, never positional: the flag is a bool among nulls (ADR-0016, Decision 6).
            code.Line(
                $"        new string[] {{ {key} }}, {GeneratedSyntax.Literal(generated.Columns[0].ColumnName)}, null, null{GeneratedFlag});"
            );

            return;
        }

        code.Line(
            map.Version is { } version
                ? $"        new string[] {{ {key} }}, {GeneratedSyntax.Literal(version.Columns[0].ColumnName)});"
                : $"        new string[] {{ {key} }});"
        );
    }

    /// <summary>
    /// The last arguments of a shape only the full overload takes, that of an immutable entity
    /// (ADR-0032, Decision 7) or of a hierarchy: every table-level fact, named where it is a flag.
    /// </summary>
    private void WriteFullShapeArguments(string key, string? hierarchyArguments)
    {
        var version = map.Version is { } mapped
            ? GeneratedSyntax.Literal(mapped.Columns[0].ColumnName)
            : "null";

        var tenant = map.Tenant is { } tenantMember
            ? $"{GeneratedSyntax.Literal(tenantMember.Columns[0].ColumnName)}, typeof(global::System.Guid)"
            : "null, null";

        var generated = map.Version is { IsGeneratedVersion: true } ? "true" : "false";
        var mutable = map.IsMutable ? "true" : "false";
        var hierarchy = hierarchyArguments is null ? "" : $", {hierarchyArguments}";

        code.Line(
            $"        new string[] {{ {key} }}, {version}, {tenant}, versionGenerated: {generated}, mutable: {mutable}{hierarchy});"
        );
    }

    /// <summary>The definitions of the shape's columns, in shape order, which schema validation compares (ADR-0029).</summary>
    public void WriteColumnDefinitionsField(IReadOnlyList<MappedColumn> shapeColumns)
    {
        code.Line();
        code.Line($"private static readonly {ColumnDefinitionList} {CachedColumnDefinitions} =");
        code.Line($"    new {TorporRuntime.ColumnDefinition}[]");
        code.Line("    {");

        foreach (var column in shapeColumns)
        {
            var isVersion = map.Version is { } version && column == version.Columns[0];

            code.Line($"        {column.DefinitionExpression(isVersion)},");
        }

        code.Line("    };");
    }

    /// <summary>The <c>TableName</c> of the shape: the table, after its schema when the mapping declares one.</summary>
    private string TableNameExpression()
    {
        var name = GeneratedSyntax.Literal(map.Table.Name);

        return map.Table.Schema is { } schema
            ? $"{TorporRuntime.TableName}.From({GeneratedSyntax.Literal(schema)}, {name})"
            : $"{TorporRuntime.TableName}.From({name})";
    }
}
