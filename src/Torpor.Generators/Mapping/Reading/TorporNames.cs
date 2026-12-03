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

    /// <summary>Parameter of <c>Table</c> and <c>Column</c>.</summary>
    public const string NameParameter = "name";

    /// <summary>Parameter of <c>Id</c>, <c>Field</c> and <c>Component</c>.</summary>
    public const string FieldParameter = "field";

    /// <summary>Parameter of <c>Property</c>.</summary>
    public const string PropertyParameter = "property";

    /// <summary>Parameter of <c>Component</c> that declares its columns.</summary>
    public const string MapParameter = "map";

    public static bool IsClassMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ClassMapping`1");

    public static bool IsComponentMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ComponentMapping`1");

    public static bool IsColumnMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ColumnMapping`1");

    public static bool IsValueConverter(INamedTypeSymbol type) =>
        type.OriginalDefinition.MetadataName == "IValueConverter`2"
        && type.ContainingNamespace is { Name: "Conversion" } conversion
        && IsMappingNamespace(conversion.ContainingNamespace);

    private static bool IsMappingType(INamedTypeSymbol type, string metadataName) =>
        type.OriginalDefinition.MetadataName == metadataName
        && IsMappingNamespace(type.ContainingNamespace);

    private static bool IsMappingNamespace(INamespaceSymbol? @namespace) =>
        @namespace
            is {
                Name: "Mapping",
                ContainingNamespace: { Name: "Torpor", ContainingNamespace.IsGlobalNamespace: true }
            };
}
