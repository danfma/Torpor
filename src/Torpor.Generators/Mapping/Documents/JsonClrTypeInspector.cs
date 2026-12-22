using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>Result of inspecting <c>JsonConverterAttribute</c> (and subclasses) on a symbol.</summary>
internal enum ConverterAttributeKind
{
    None,
    ExplicitType,
    CustomSubclass,
    InvalidArgument,
}

internal readonly record struct ConverterAttributeMatch(
    ConverterAttributeKind Kind,
    ITypeSymbol? ConverterType,
    string? DisplayName
);

internal readonly record struct MemberCandidate(ISymbol Symbol, string Name, ITypeSymbol Type);

/// <summary>
/// Roslyn symbol inspection helpers for <c>System.Text.Json</c> document schemas: serializable
/// member collection, inherited <c>override</c> attributes, converter attributes, scalars,
/// collections, dictionaries, and unsupported leaf detection (ADR-0037, Decision 1).
/// </summary>
internal static class JsonClrTypeInspector
{
    public const string SerializationNamespace = "System.Text.Json.Serialization";
    public const string JsonNamespace = "System.Text.Json";
    public const string JsonNodesNamespace = "System.Text.Json.Nodes";
    public const string OptionsAttribute = "JsonSourceGenerationOptionsAttribute";
    public const string PropertyNameAttribute = "JsonPropertyNameAttribute";
    public const string IgnoreAttribute = "JsonIgnoreAttribute";
    public const string IncludeAttribute = "JsonIncludeAttribute";
    public const string ConverterAttribute = "JsonConverterAttribute";
    public const string StringEnumConverterType = "JsonStringEnumConverter";
    public const string StringEnumMemberNameAttribute = "JsonStringEnumMemberNameAttribute";
    public const string PolymorphicAttribute = "JsonPolymorphicAttribute";
    public const string DerivedTypeAttribute = "JsonDerivedTypeAttribute";
    public const string ExtensionDataAttribute = "JsonExtensionDataAttribute";
    public const string ConverterBaseType = "JsonConverter";
    public const string ConverterFactoryBaseType = "JsonConverterFactory";

    public static List<MemberCandidate> CollectSerializableMembers(
        ITypeSymbol type,
        JsonContextOptions options
    )
    {
        var result = new List<MemberCandidate>();
        var overriddenProperties = new HashSet<IPropertySymbol>(SymbolEqualityComparer.Default);

        for (
            var current = type;
            current is not null
                && current.SpecialType
                    is not (SpecialType.System_Object or SpecialType.System_ValueType);
            current = current.BaseType
        )
        {
            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic)
                {
                    continue;
                }

                if (member is IPropertySymbol property)
                {
                    if (
                        property.IsIndexer
                        || property.ExplicitInterfaceImplementations.Length > 0
                        || overriddenProperties.Contains(property)
                    )
                    {
                        continue;
                    }

                    var hasInclude = HasAttribute(
                        property,
                        SerializationNamespace,
                        IncludeAttribute
                    );

                    var getter = EffectiveGetter(property);

                    var getterAccessible =
                        getter is not null
                        && (
                            getter.DeclaredAccessibility == Accessibility.Public
                            || (
                                property.DeclaredAccessibility == Accessibility.Public && hasInclude
                            )
                        );

                    if (!getterAccessible)
                    {
                        continue;
                    }

                    if (options.IgnoreReadOnlyProperties)
                    {
                        var setter = EffectiveSetter(property);

                        var setterAccessible =
                            setter is not null
                            && (
                                setter.DeclaredAccessibility == Accessibility.Public
                                || (
                                    property.DeclaredAccessibility == Accessibility.Public
                                    && hasInclude
                                )
                            );

                        if (!setterAccessible)
                        {
                            continue;
                        }
                    }

                    for (
                        var baseProp = property.OverriddenProperty;
                        baseProp is not null;
                        baseProp = baseProp.OverriddenProperty
                    )
                    {
                        overriddenProperties.Add(baseProp);
                    }

                    result.Add(new MemberCandidate(property, property.Name, property.Type));
                }
                else if (member is IFieldSymbol field)
                {
                    if (
                        field.IsImplicitlyDeclared
                        || field.IsConst
                        || field.DeclaredAccessibility != Accessibility.Public
                    )
                    {
                        continue;
                    }

                    if (options.IgnoreReadOnlyFields && field.IsReadOnly)
                    {
                        continue;
                    }

                    var hasInclude = HasAttribute(field, SerializationNamespace, IncludeAttribute);

                    if (!options.IncludeFields && !hasInclude)
                    {
                        continue;
                    }

                    result.Add(new MemberCandidate(field, field.Name, field.Type));
                }
            }
        }

        return result;
    }

    public static JsonScalarShape? TryGetScalarShape(ITypeSymbol type) =>
        type.SpecialType switch
        {
            SpecialType.System_Byte => new JsonScalarShape("byte", JsonScalarKind.Int16, "short"),
            SpecialType.System_SByte => new JsonScalarShape("sbyte", JsonScalarKind.Int16, "short"),
            SpecialType.System_Int16 => new JsonScalarShape("short", JsonScalarKind.Int16, "short"),
            SpecialType.System_UInt16 => new JsonScalarShape("ushort", JsonScalarKind.Int32, "int"),
            SpecialType.System_Int32 => new JsonScalarShape("int", JsonScalarKind.Int32, "int"),
            SpecialType.System_UInt32 => new JsonScalarShape("uint", JsonScalarKind.Int64, "long"),
            SpecialType.System_Int64 => new JsonScalarShape("long", JsonScalarKind.Int64, "long"),
            SpecialType.System_Decimal => new JsonScalarShape(
                "decimal",
                JsonScalarKind.Decimal,
                "decimal"
            ),
            SpecialType.System_Single => new JsonScalarShape(
                "float",
                JsonScalarKind.Float32,
                "float"
            ),
            SpecialType.System_Double => new JsonScalarShape(
                "double",
                JsonScalarKind.Float64,
                "double"
            ),
            SpecialType.System_Boolean => new JsonScalarShape(
                "bool",
                JsonScalarKind.Boolean,
                "bool"
            ),
            SpecialType.System_DateTime => new JsonScalarShape(
                "global::System.DateTime",
                JsonScalarKind.DateTime,
                "global::System.DateTime"
            ),
            _ => TryGetSystemStructScalar(type),
        };

    public static (JsonScalarKind Kind, string BindType)? TryGetNumericEnumStorage(
        INamedTypeSymbol enumType
    ) =>
        enumType.EnumUnderlyingType?.SpecialType switch
        {
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 => (
                JsonScalarKind.Int16,
                "short"
            ),
            SpecialType.System_UInt16 or SpecialType.System_Int32 => (JsonScalarKind.Int32, "int"),
            SpecialType.System_UInt32 or SpecialType.System_Int64 => (JsonScalarKind.Int64, "long"),
            _ => null,
        };

    public static bool IsUnsupportedLeafType(ITypeSymbol type, out string reason)
    {
        if (IsByteArray(type))
        {
            reason = "byte[] is serialized as base64 text";
            return true;
        }

        if (type.SpecialType is SpecialType.System_UInt64)
        {
            reason = "ulong exceeds PostgreSQL integer range";
            return true;
        }

        if (type.SpecialType is SpecialType.System_Char)
        {
            reason = "char has no typed jsonb comparison descriptor";
            return true;
        }

        var ns = type.ContainingNamespace?.ToDisplayString();

        if (ns == "System")
        {
            switch (type.Name)
            {
                case "TimeSpan":
                    reason = "System.Text.Json TimeSpan format fails PostgreSQL ::interval cast";
                    return true;
                case "Uri":
                case "Version":
                case "Half":
                case "Int128":
                case "UInt128":
                    reason = $"{type.Name} has no typed jsonb comparison descriptor";
                    return true;
            }
        }

        if (ns == JsonNamespace && type.Name is "JsonElement" or "JsonDocument")
        {
            reason = $"{type.Name} has no statically known scalar shape";
            return true;
        }

        if (
            ns == JsonNodesNamespace
            && type.Name is "JsonNode" or "JsonObject" or "JsonArray" or "JsonValue"
        )
        {
            reason = $"{type.Name} has no statically known scalar shape";
            return true;
        }

        reason = "";
        return false;
    }

    public static bool IsNonObjectShapeKind(ITypeSymbol type) =>
        type.IsRefLikeType
        || type.TypeKind is TypeKind.Interface or TypeKind.Delegate or TypeKind.TypeParameter
        || type.SpecialType == SpecialType.System_Object;

    public static bool IsByteArray(ITypeSymbol type) =>
        type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte };

    public static bool IsNonNullableValueType(ITypeSymbol type) =>
        type.IsValueType && type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;

    public static ITypeSymbol UnwrapNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

    public static bool IsPublicType(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => IsPublicType(array.ElementType),
            INamedTypeSymbol named => named.DeclaredAccessibility == Accessibility.Public
                && (named.ContainingType is null || IsPublicType(named.ContainingType))
                && named.TypeArguments.All(IsPublicType),
            _ => type.SpecialType != SpecialType.None,
        };

    public static bool TryGetDictionaryTypes(
        ITypeSymbol type,
        out ITypeSymbol keyType,
        out ITypeSymbol valueType
    )
    {
        if (type.SpecialType != SpecialType.System_String)
        {
            var dict = type
                .AllInterfaces.Prepend(type as INamedTypeSymbol)
                .OfType<INamedTypeSymbol>()
                .FirstOrDefault(named =>
                    named.IsGenericType
                    && named.Arity == 2
                    && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic"
                    && named.Name is "IDictionary" or "IReadOnlyDictionary"
                );

            if (dict is not null)
            {
                keyType = dict.TypeArguments[0];
                valueType = dict.TypeArguments[1];
                return true;
            }
        }

        keyType = type;
        valueType = type;
        return false;
    }

    public static bool IsStringCollection(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String)
        {
            return false;
        }

        if (type is IArrayTypeSymbol array)
        {
            return array.ElementType.SpecialType == SpecialType.System_String;
        }

        return type
            .AllInterfaces.Prepend(type as INamedTypeSymbol)
            .OfType<INamedTypeSymbol>()
            .Any(named =>
                named.OriginalDefinition.SpecialType
                    == SpecialType.System_Collections_Generic_IEnumerable_T
                && named.TypeArguments[0].SpecialType == SpecialType.System_String
            );
    }

    public static bool IsAnyCollection(ITypeSymbol type) =>
        type.SpecialType != SpecialType.System_String
        && (
            type is IArrayTypeSymbol
            || type.AllInterfaces.Prepend(type as INamedTypeSymbol)
                .OfType<INamedTypeSymbol>()
                .Any(named =>
                    named.OriginalDefinition.SpecialType
                        is SpecialType.System_Collections_Generic_IEnumerable_T
                            or SpecialType.System_Collections_IEnumerable
                )
        );

    public static bool IsFlagsEnum(INamedTypeSymbol enumType) =>
        enumType
            .GetAttributes()
            .Any(attribute =>
                attribute.AttributeClass
                    is {
                        Name: "FlagsAttribute",
                        ContainingNamespace:
                        { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                    }
            );

    /// <summary>
    /// Inspects <c>[JsonConverter(...)]</c> and any custom subclass of
    /// <c>JsonConverterAttribute</c> on <paramref name="symbol"/> (walking
    /// <see cref="IPropertySymbol.OverriddenProperty"/> for overridden properties).
    /// </summary>
    public static ConverterAttributeMatch InspectConverterAttribute(ISymbol symbol)
    {
        foreach (var attribute in AttributesOf(symbol))
        {
            var attributeClass = attribute.AttributeClass;

            if (
                attributeClass is null
                || !InheritsFrom(attributeClass, SerializationNamespace, ConverterAttribute)
            )
            {
                continue;
            }

            var isExactBase =
                attributeClass.Name == ConverterAttribute
                && attributeClass.ContainingNamespace?.ToDisplayString() == SerializationNamespace;

            if (!isExactBase)
            {
                return new ConverterAttributeMatch(
                    ConverterAttributeKind.CustomSubclass,
                    null,
                    TypeDisplay.Readable(attributeClass)
                );
            }

            if (
                attribute.ConstructorArguments.Length != 1
                || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Error
                || attribute.ConstructorArguments[0].Value is not ITypeSymbol converterType
                || converterType.TypeKind == TypeKind.Error
            )
            {
                return new ConverterAttributeMatch(
                    ConverterAttributeKind.InvalidArgument,
                    null,
                    TypeDisplay.Readable(attributeClass)
                );
            }

            return new ConverterAttributeMatch(
                ConverterAttributeKind.ExplicitType,
                converterType,
                TypeDisplay.Readable(converterType)
            );
        }

        return new ConverterAttributeMatch(ConverterAttributeKind.None, null, null);
    }

    public static bool IsExactJsonStringEnumConverter(ITypeSymbol type, out ITypeSymbol? targetEnum)
    {
        if (
            type is INamedTypeSymbol named
            && named.OriginalDefinition.Name == StringEnumConverterType
            && named.ContainingNamespace?.ToDisplayString() == SerializationNamespace
        )
        {
            targetEnum = named.Arity == 1 ? named.TypeArguments[0] : null;
            return true;
        }

        targetEnum = null;
        return false;
    }

    public static bool IsSubtypeOfJsonStringEnumConverter(ITypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (IsExactJsonStringEnumConverter(current, out _))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryGetGenericConverterTarget(ITypeSymbol type, out ITypeSymbol target)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (
                current is INamedTypeSymbol { Arity: 1 } named
                && named.OriginalDefinition.Name == ConverterBaseType
                && named.ContainingNamespace?.ToDisplayString() == SerializationNamespace
            )
            {
                target = named.TypeArguments[0];
                return true;
            }
        }

        target = type;
        return false;
    }

    public static bool InheritsFrom(ITypeSymbol type, string ns, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == name && current.ContainingNamespace?.ToDisplayString() == ns)
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasAttribute(ISymbol symbol, string ns, string name) =>
        FindAttribute(symbol, ns, name) is not null;

    /// <summary>
    /// Finds an attribute on <paramref name="symbol"/>, walking
    /// <see cref="IPropertySymbol.OverriddenProperty"/> from most-derived to base for properties.
    /// </summary>
    public static AttributeData? FindAttribute(ISymbol symbol, string ns, string name) =>
        AttributesOf(symbol)
            .FirstOrDefault(attribute =>
                attribute.AttributeClass is { } attributeClass
                && attributeClass.Name == name
                && attributeClass.ContainingNamespace?.ToDisplayString() == ns
            );

    private static IMethodSymbol? EffectiveGetter(IPropertySymbol property)
    {
        for (var current = property; current is not null; current = current.OverriddenProperty)
        {
            if (current.GetMethod is { } getter)
            {
                return getter;
            }
        }

        return null;
    }

    private static IMethodSymbol? EffectiveSetter(IPropertySymbol property)
    {
        for (var current = property; current is not null; current = current.OverriddenProperty)
        {
            if (current.SetMethod is { } setter)
            {
                return setter;
            }
        }

        return null;
    }

    private static IEnumerable<AttributeData> AttributesOf(ISymbol symbol)
    {
        if (symbol is IPropertySymbol property)
        {
            for (var current = property; current is not null; current = current.OverriddenProperty)
            {
                foreach (var attribute in current.GetAttributes())
                {
                    yield return attribute;
                }
            }

            yield break;
        }

        foreach (var attribute in symbol.GetAttributes())
        {
            yield return attribute;
        }
    }

    private static JsonScalarShape? TryGetSystemStructScalar(ITypeSymbol type)
    {
        if (
            type
            is not INamedTypeSymbol
            {
                ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
            } named
        )
        {
            return null;
        }

        return named.Name switch
        {
            "Guid" => new JsonScalarShape(
                "global::System.Guid",
                JsonScalarKind.Guid,
                "global::System.Guid"
            ),
            "DateTimeOffset" => new JsonScalarShape(
                "global::System.DateTimeOffset",
                JsonScalarKind.DateTimeOffset,
                "global::System.DateTimeOffset"
            ),
            "DateOnly" => new JsonScalarShape(
                "global::System.DateOnly",
                JsonScalarKind.DateOnly,
                "global::System.DateOnly"
            ),
            "TimeOnly" => new JsonScalarShape(
                "global::System.TimeOnly",
                JsonScalarKind.TimeOnly,
                "global::System.TimeOnly"
            ),
            _ => null,
        };
    }
}
