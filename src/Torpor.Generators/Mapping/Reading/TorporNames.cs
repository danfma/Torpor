using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The only place that names the mapping DSL of the <c>Torpor</c> package (types and methods) as the
/// reader recognizes it. Generator and runtime ship in the same package (ADR-0003), so a rename there
/// must be mirrored here.
/// </summary>
internal static class TorporNames
{
    public const string Schema = "Schema";

    public const string Table = "Table";

    public const string Id = "Id";

    public const string Field = "Field";

    public const string Version = "Version";

    public const string TenantId = "TenantId";

    public const string Property = "Property";

    public const string Component = "Component";

    public const string ManyToOne = "ManyToOne";

    public const string OneToMany = "OneToMany";

    public const string Inverse = "Inverse";

    public const string Key = "Key";

    /// <summary>Parameter of <c>Key</c>.</summary>
    public const string ColumnParameter = "column";

    public const string Cascade = "Cascade";

    public const string BatchSize = "BatchSize";

    public const string OptimisticLock = "OptimisticLock";

    public const string Column = "Column";

    public const string ConvertedBy = "ConvertedBy";

    public const string DeclaredOn = "DeclaredOn";

    public const string AsJsonb = "AsJsonb";

    /// <summary>Parameter of <c>AsJsonb</c>: the System.Text.Json metadata of the document.</summary>
    public const string TypeInfoParameter = "typeInfo";

    /// <summary>The member of a <c>JsonSerializerContext</c> that holds its generated instance.</summary>
    public const string DefaultContextMember = "Default";

    public const string Generated = "Generated";

    /// <summary>Parameter of <c>Generated</c>.</summary>
    public const string GenerationParameter = "generation";

    /// <summary>The value of <c>VersionGeneration.Never</c>: a counter the session increments.</summary>
    public const int GenerationNever = 0;

    /// <summary>The value of <c>VersionGeneration.Always</c>: a version the database sets.</summary>
    public const int GenerationAlways = 1;

    /// <summary>Parameter of <c>Schema</c>, <c>Table</c> and <c>Column</c>.</summary>
    public const string NameParameter = "name";

    /// <summary>Parameter of <c>Id</c>, <c>Field</c> and <c>Component</c>.</summary>
    public const string FieldParameter = "field";

    /// <summary>Parameter of <c>Inverse</c>.</summary>
    public const string ChildFieldParameter = "childField";

    /// <summary>Parameter of <c>BatchSize</c>.</summary>
    public const string SizeParameter = "size";

    /// <summary>Parameter of <c>OptimisticLock</c>.</summary>
    public const string EnabledParameter = "enabled";

    /// <summary>Parameter of <c>Cascade</c>.</summary>
    public const string StylesParameter = "styles";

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

    /// <summary>The static class of the lifted <c>ConvertedBy</c> extensions for nullable fields.</summary>
    public static bool IsNullableColumnConversion(INamedTypeSymbol type) =>
        type.MetadataName == "NullableColumnConversion"
        && IsMappingNamespace(type.ContainingNamespace);

    /// <summary>The static class of the <c>AsJsonb</c> extensions.</summary>
    public static bool IsJsonbColumnMapping(INamedTypeSymbol type) =>
        type.MetadataName == "JsonbColumnMapping" && IsMappingNamespace(type.ContainingNamespace);

    /// <summary>Whether a type is <c>System.Text.Json.Serialization.JsonSerializerContext</c> or derives from it.</summary>
    public static bool IsJsonSerializerContext(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var isContext =
                current.Name == "JsonSerializerContext"
                && current.ContainingNamespace?.ToDisplayString()
                    == "System.Text.Json.Serialization";

            if (isContext)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The closed or open <c>System.Text.Json.Serialization.Metadata.JsonTypeInfo&lt;T&gt;</c>.</summary>
    public static bool IsJsonTypeInfo(ITypeSymbol type) =>
        type is INamedTypeSymbol { Arity: 1 } named
        && named.OriginalDefinition.Name == "JsonTypeInfo"
        && named.ContainingNamespace?.ToDisplayString()
            == "System.Text.Json.Serialization.Metadata";

    public static bool IsVersionMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "VersionMapping`1");

    public static bool IsReferenceMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ReferenceMapping`2");

    public static bool IsOneToManyMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "OneToManyMapping`1");

    /// <summary>Whether a method is one the chain of a column, a reference or a collection can continue with.</summary>
    public static bool IsColumnModifier(INamedTypeSymbol type) =>
        IsColumnMapping(type)
        || IsVersionMapping(type)
        || IsNullableColumnConversion(type)
        || IsJsonbColumnMapping(type)
        || IsReferenceMapping(type)
        || IsOneToManyMapping(type);

    public static bool IsValueConverter(INamedTypeSymbol type) =>
        type.OriginalDefinition.MetadataName == "IValueConverter`2"
        && IsTorporNamespace(type.ContainingNamespace, "Conversion");

    private static bool IsMappingType(INamedTypeSymbol type, string metadataName) =>
        type.OriginalDefinition.MetadataName == metadataName
        && IsMappingNamespace(type.ContainingNamespace);

    private static bool IsMappingNamespace(INamespaceSymbol? @namespace) =>
        IsTorporNamespace(@namespace, "Mapping");

    /// <summary>Whether a namespace is exactly <c>Torpor.&lt;name&gt;</c>.</summary>
    private static bool IsTorporNamespace(INamespaceSymbol? @namespace, string name) =>
        @namespace
            is {
                ContainingNamespace: { Name: "Torpor", ContainingNamespace.IsGlobalNamespace: true }
            }
        && @namespace.Name == name;
}
