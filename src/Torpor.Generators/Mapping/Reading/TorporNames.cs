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

    public const string Discriminator = "Discriminator";

    public const string DiscriminatorValue = "DiscriminatorValue";

    public const string ValueParameter = "value";

    public const string Mutable = "Mutable";

    public const string Id = "Id";

    public const string Field = "Field";

    public const string Version = "Version";

    public const string TenantId = "TenantId";

    public const string Property = "Property";

    public const string Component = "Component";

    public const string ComponentAsId = "ComponentAsId";

    public const string ManyToOne = "ManyToOne";

    public const string OneToMany = "OneToMany";

    public const string Bag = "Bag";

    /// <summary>The collection of a many-to-many association, and its modifier that names the target key.</summary>
    public const string ManyToMany = "ManyToMany";

    public const string TenantColumn = "TenantColumn";

    public const string Element = "Element";

    public const string KeyOnly = "KeyOnly";

    public const string Inverse = "Inverse";

    public const string Key = "Key";

    /// <summary>Parameter of <c>Key</c>.</summary>
    public const string ColumnParameter = "column";

    public const string Cascade = "Cascade";

    public const string BatchSize = "BatchSize";

    public const string OptimisticLock = "OptimisticLock";

    public const string Column = "Column";

    /// <summary>The composite spelling of <c>Column</c>, for a reference to a composite key (ADR-0026).</summary>
    public const string Columns = "Columns";

    public const string ConvertedBy = "ConvertedBy";

    public const string DeclaredOn = "DeclaredOn";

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

    /// <summary>Parameter of <c>Inverse</c> of a <c>ManyToMany</c>.</summary>
    public const string TargetFieldParameter = "targetField";

    /// <summary>Parameter of <c>BatchSize</c>.</summary>
    public const string SizeParameter = "size";

    /// <summary>Parameter of <c>OptimisticLock</c>.</summary>
    public const string EnabledParameter = "enabled";

    /// <summary>Parameter of <c>Mutable</c>.</summary>
    public const string MutableParameter = "mutable";

    /// <summary>Parameter of <c>Cascade</c>.</summary>
    public const string StylesParameter = "styles";

    /// <summary>Parameter of <c>Property</c>.</summary>
    public const string PropertyParameter = "property";

    /// <summary>Parameter of <c>Component</c> that declares its columns.</summary>
    public const string MapParameter = "map";

    public static bool IsClassMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ClassMapping`1");

    public static bool IsSubclassMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "SubclassMapping`1");

    public static bool IsDiscriminatorMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "DiscriminatorMapping`1");

    public static bool IsComponentMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ComponentMapping`1");

    public static bool IsColumnMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ColumnMapping`1");

    /// <summary>The static class of the lifted <c>ConvertedBy</c> extensions for nullable fields.</summary>
    public static bool IsNullableColumnConversion(INamedTypeSymbol type) =>
        type.MetadataName == "NullableColumnConversion"
        && IsMappingNamespace(type.ContainingNamespace);

    /// <summary>The static class of the <c>AsInteger</c>, <c>AsString</c> and <c>AsNativeEnum</c> extensions for enum columns.</summary>
    public static bool IsEnumColumnMapping(INamedTypeSymbol type) =>
        type.MetadataName == "EnumColumnMapping" && IsMappingNamespace(type.ContainingNamespace);

    /// <summary>The static class of the <c>AsJsonb</c> extensions.</summary>
    public static bool IsJsonbColumnMapping(INamedTypeSymbol type) =>
        type.MetadataName == "JsonbColumnMapping" && IsMappingNamespace(type.ContainingNamespace);

    public static bool IsVersionMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "VersionMapping`1");

    public static bool IsReferenceMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ReferenceMapping`2");

    public static bool IsOneToManyMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "OneToManyMapping`1");

    public static bool IsManyToManyMapping(INamedTypeSymbol type) =>
        IsMappingType(type, "ManyToManyMapping`1");

    public static bool IsBagMapping(INamedTypeSymbol type) => IsMappingType(type, "BagMapping`1");

    public static bool IsBagMappingExtensions(INamedTypeSymbol type) =>
        type.MetadataName == "BagMappingExtensions" && IsMappingNamespace(type.ContainingNamespace);

    /// <summary>Whether a method is one the chain of a column, a discriminator, a reference or a collection can continue with.</summary>
    public static bool IsColumnModifier(INamedTypeSymbol type) =>
        IsColumnMapping(type)
        || IsDiscriminatorMapping(type)
        || IsVersionMapping(type)
        || IsNullableColumnConversion(type)
        || IsJsonbColumnMapping(type)
        || IsEnumColumnMapping(type)
        || IsReferenceMapping(type)
        || IsOneToManyMapping(type)
        || IsManyToManyMapping(type)
        || IsBagMapping(type)
        || IsBagMappingExtensions(type);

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
