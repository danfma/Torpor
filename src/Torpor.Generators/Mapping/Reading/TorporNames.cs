using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The only place that names the mapping DSL of the <c>Torpor</c> package (types and methods) as the
/// reader recognizes it. Generator and runtime ship in the same package (ADR-0003), so a rename there
/// must be mirrored here.
/// </summary>
internal static class TorporNames
{
    public const string Table = "Table";

    public const string Id = "Id";

    public const string Field = "Field";

    public const string Property = "Property";

    public const string Component = "Component";

    public const string Column = "Column";

    public const string ConvertedBy = "ConvertedBy";

    public const string DeclaredOn = "DeclaredOn";

    public static bool IsClassMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ClassMapping`1");

    public static bool IsComponentMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ComponentMapping`1");

    public static bool IsColumnMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ColumnMapping`1");

    private static bool IsMappingType(INamedTypeSymbol type, string metadataName) =>
        type.OriginalDefinition.MetadataName == metadataName
        && type.ContainingNamespace
            is {
                Name: "Mapping",
                ContainingNamespace: { Name: "Torpor", ContainingNamespace.IsGlobalNamespace: true }
            };
}
