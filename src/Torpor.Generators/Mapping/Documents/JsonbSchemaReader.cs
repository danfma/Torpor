using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// Statically extracts the wire JSON schema of an <c>AsJsonb</c> column from Roslyn symbols on its
/// <c>JsonSerializerContext</c> and document CLR graph (ADR-0037, Decision 1). Never executes user
/// code or calls <c>System.Text.Json</c>.
/// </summary>
internal sealed class JsonbSchemaReader
{
    public const int MaxDepth = 8;
    public const int MaxExpandedInstances = 256;

    private const string SerializationNamespace = "System.Text.Json.Serialization";
    private const string JsonNamespace = "System.Text.Json";
    private const string JsonNodesNamespace = "System.Text.Json.Nodes";
    private const string OptionsAttribute = "JsonSourceGenerationOptionsAttribute";
    private const string PropertyNameAttribute = "JsonPropertyNameAttribute";
    private const string IgnoreAttribute = "JsonIgnoreAttribute";
    private const string IncludeAttribute = "JsonIncludeAttribute";
    private const string ConverterAttribute = "JsonConverterAttribute";
    private const string StringEnumConverterType = "JsonStringEnumConverter";
    private const string StringEnumMemberNameAttribute = "JsonStringEnumMemberNameAttribute";
    private const string PolymorphicAttribute = "JsonPolymorphicAttribute";
    private const string DerivedTypeAttribute = "JsonDerivedTypeAttribute";
    private const string ExtensionDataAttribute = "JsonExtensionDataAttribute";
    private const string ConverterBaseType = "JsonConverter";
    private const string ConverterFactoryBaseType = "JsonConverterFactory";

    // Exact System.Text.Json.Serialization.JsonIgnoreCondition values.
    private const int IgnoreNever = 0;
    private const int IgnoreAlways = 1;
    private const int IgnoreWhenWritingDefault = 2;
    private const int IgnoreWhenWritingNull = 3;
    private const int IgnoreWhenWriting = 4;
    private const int IgnoreWhenReading = 5;

    // Exact System.Text.Json.Serialization.JsonKnownReferenceHandler values.
    private const int ReferenceHandlerPreserve = 1;

    private readonly Action<DiagnosticDescriptor, SyntaxNode, string[]> _report;
    private readonly SyntaxNode _site;
    private readonly string _columnDescription;
    private readonly string _columnCriteriaName;
    private readonly HashSet<ITypeSymbol> _ancestors = new(SymbolEqualityComparer.Default);
    private readonly HashSet<string> _reportedDiagnostics = new(StringComparer.Ordinal);
    private readonly HashSet<ITypeSymbol> _customConverterTargets = new(
        SymbolEqualityComparer.Default
    );
    private readonly HashSet<ITypeSymbol> _stringEnumConverterTargets = new(
        SymbolEqualityComparer.Default
    );

    private int _expandedInstances;
    private bool _depthLimitReported;
    private bool _instanceLimitReported;
    private bool _allExposedTypesArePublic = true;
    private ContextOptions _options;

    private JsonbSchemaReader(
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
        SyntaxNode site,
        string columnDescription,
        string columnCriteriaName
    )
    {
        _report = report;
        _site = site;
        _columnDescription = columnDescription;
        _columnCriteriaName = columnCriteriaName;
    }

    /// <summary>Reads the compile-time schema for one <c>AsJsonb</c> mapping.</summary>
    public static JsonbSchema Read(
        ITypeSymbol document,
        INamedTypeSymbol? context,
        string metadataExpression,
        SyntaxNode site,
        string columnDescription,
        string columnCriteriaName,
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report
    )
    {
        var isDocumentPublic = IsPublicType(document);

        if (context is null)
        {
            report(
                MappingDiagnostics.StaticJsonTypeInfoMetadata,
                site,
                [columnDescription, metadataExpression]
            );

            return JsonbSchema.Opaque(isDocumentPublic);
        }

        var reader = new JsonbSchemaReader(report, site, columnDescription, columnCriteriaName)
        {
            _allExposedTypesArePublic = isDocumentPublic,
        };

        return reader.ReadFromContext(document, context);
    }

    /// <summary>
    /// Applies one of the six <c>JsonKnownNamingPolicy</c> constants (0..5) without referencing
    /// <c>System.Text.Json</c> (which <c>netstandard2.0</c> generators do not reference).
    /// </summary>
    internal static string ApplyNamingPolicy(string name, int policyValue) =>
        policyValue switch
        {
            0 => name,
            1 => ConvertCamelCase(name),
            2 => ConvertSeparator(name, '_', upper: false),
            3 => ConvertSeparator(name, '_', upper: true),
            4 => ConvertSeparator(name, '-', upper: false),
            5 => ConvertSeparator(name, '-', upper: true),
            _ => name,
        };

    private JsonbSchema ReadFromContext(ITypeSymbol document, INamedTypeSymbol context)
    {
        _options = ReadContextOptions(context);

        if (_options.StopsRootInference)
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        var unwrapped = UnwrapNullable(document);

        if (unwrapped.TypeKind == TypeKind.Error)
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (HasCustomConverterForRoot(unwrapped, out var reason))
        {
            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"root:{TypeDisplay.Identity(unwrapped)}",
                _columnDescription,
                reason
            );

            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (TryGetDictionaryTypes(unwrapped, out var keyType, out var valueType))
        {
            if (keyType.SpecialType != SpecialType.System_String)
            {
                ReportOnce(
                    MappingDiagnostics.UnsupportedJsonLeafType,
                    $"dict-key:{TypeDisplay.Identity(unwrapped)}",
                    _columnDescription,
                    _columnCriteriaName,
                    TypeDisplay.Readable(unwrapped),
                    "dictionary keys are not string"
                );

                return JsonbSchema.Opaque(_allExposedTypesArePublic);
            }

            var entry = ExpandNode(
                valueType,
                depth: 1,
                memberPath: $"{_columnCriteriaName}.Entry",
                memberConverter: null,
                allowStringEnumFromContext: _options.UseStringEnumConverter
            );

            return entry is null
                ? JsonbSchema.Opaque(_allExposedTypesArePublic)
                : new JsonbSchema(
                    JsonRootKind.StringDictionary,
                    null,
                    entry,
                    _allExposedTypesArePublic
                );
        }

        if (IsStringCollection(unwrapped))
        {
            return new JsonbSchema(JsonRootKind.StringArray, null, null, _allExposedTypesArePublic);
        }

        if (IsByteArray(unwrapped) || IsAnyCollection(unwrapped))
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        var rootObject = ExpandObject(unwrapped, depth: 0, pathDisplay: _columnCriteriaName);

        return new JsonbSchema(JsonRootKind.Object, rootObject, null, _allExposedTypesArePublic);
    }

    private ContextOptions ReadContextOptions(INamedTypeSymbol context)
    {
        var attribute = FindAttribute(context, SerializationNamespace, OptionsAttribute);

        if (attribute is null)
        {
            return new ContextOptions(
                PropertyNamingPolicy: 0,
                DefaultIgnoreCondition: IgnoreNever,
                IncludeFields: false,
                UseStringEnumConverter: false,
                StopsRootInference: false
            );
        }

        var propertyNamingPolicy = 0;
        var defaultIgnoreCondition = IgnoreNever;
        var includeFields = false;
        var useStringEnumConverter = false;
        var stopsRootInference = false;
        var contextName = TypeDisplay.Readable(context);

        foreach (var named in attribute.NamedArguments)
        {
            var constant = named.Value;

            if (constant.Kind == TypedConstantKind.Error)
            {
                ReportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"opt-err:{contextName}:{named.Key}",
                    _columnDescription,
                    contextName,
                    $"'{named.Key}' is not a readable compile-time constant"
                );

                continue;
            }

            switch (named.Key)
            {
                case "PropertyNamingPolicy":
                    if (constant.Value is not int naming || naming is < 0 or > 5)
                    {
                        ReportOnce(
                            MappingDiagnostics.InvalidJsonAttributeArgument,
                            $"opt-naming:{contextName}",
                            _columnDescription,
                            contextName,
                            $"PropertyNamingPolicy value '{constant.Value}' is not a supported JsonKnownNamingPolicy (0..5)"
                        );
                    }
                    else
                    {
                        propertyNamingPolicy = naming;
                    }

                    break;

                case "DictionaryKeyPolicy":
                    if (constant.Value is not int dictNaming || dictNaming is < 0 or > 5)
                    {
                        ReportOnce(
                            MappingDiagnostics.InvalidJsonAttributeArgument,
                            $"opt-dict-naming:{contextName}",
                            _columnDescription,
                            contextName,
                            $"DictionaryKeyPolicy value '{constant.Value}' is not a supported JsonKnownNamingPolicy (0..5)"
                        );
                    }

                    break;

                case "DefaultIgnoreCondition":
                    if (constant.Value is int ignoreCondition)
                    {
                        defaultIgnoreCondition = ignoreCondition;
                    }
                    else
                    {
                        ReportOnce(
                            MappingDiagnostics.InvalidJsonAttributeArgument,
                            $"opt-ignore:{contextName}",
                            _columnDescription,
                            contextName,
                            "DefaultIgnoreCondition must be a compile-time constant"
                        );
                    }

                    break;

                case "IncludeFields":
                    if (constant.Value is bool include)
                    {
                        includeFields = include;
                    }

                    break;

                case "UseStringEnumConverter":
                    if (constant.Value is bool useStringEnum)
                    {
                        useStringEnumConverter = useStringEnum;
                    }

                    break;

                case "ReferenceHandler":
                    if (constant.Value is int refHandler && refHandler == ReferenceHandlerPreserve)
                    {
                        stopsRootInference = true;

                        ReportOnce(
                            MappingDiagnostics.UninferableJsonConverter,
                            $"ref-preserve:{contextName}",
                            _columnDescription,
                            "ReferenceHandler.Preserve wraps objects and arrays in $id/$ref/$values envelopes"
                        );
                    }

                    break;

                case "Converters":
                    if (constant.Kind == TypedConstantKind.Array && !constant.IsNull)
                    {
                        foreach (var element in constant.Values)
                        {
                            ReadContextConverter(
                                element,
                                contextName,
                                ref useStringEnumConverter,
                                ref stopsRootInference
                            );
                        }
                    }

                    break;
            }
        }

        return new ContextOptions(
            propertyNamingPolicy,
            defaultIgnoreCondition,
            includeFields,
            useStringEnumConverter,
            stopsRootInference
        );
    }

    private void ReadContextConverter(
        TypedConstant element,
        string contextName,
        ref bool useStringEnumConverter,
        ref bool stopsRootInference
    )
    {
        if (element.Kind == TypedConstantKind.Error || element.Value is not ITypeSymbol converter)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"opt-conv:{contextName}",
                _columnDescription,
                contextName,
                "Converters contains an unreadable type entry"
            );

            return;
        }

        if (IsExactJsonStringEnumConverter(converter, out var targetEnum))
        {
            if (targetEnum is null)
            {
                useStringEnumConverter = true;
            }
            else
            {
                _stringEnumConverterTargets.Add(UnwrapNullable(targetEnum));
            }

            return;
        }

        if (IsSubtypeOfJsonStringEnumConverter(converter))
        {
            stopsRootInference = true;

            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"conv-enum-sub:{TypeDisplay.Identity(converter)}",
                _columnDescription,
                TypeDisplay.Readable(converter),
                "custom JsonStringEnumConverter subclasses cannot be evaluated statically"
            );

            return;
        }

        if (TryGetGenericConverterTarget(converter, out var target))
        {
            _customConverterTargets.Add(UnwrapNullable(target));
            return;
        }

        if (InheritsFrom(converter, SerializationNamespace, ConverterFactoryBaseType))
        {
            stopsRootInference = true;

            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"factory:{TypeDisplay.Identity(converter)}",
                _columnDescription,
                $"context converter factory '{TypeDisplay.Readable(converter)}' can match arbitrary types at runtime"
            );
        }
    }

    private bool HasCustomConverterForRoot(ITypeSymbol root, out string reason)
    {
        if (_customConverterTargets.Contains(root))
        {
            reason = $"the context registers a custom converter for '{TypeDisplay.Readable(root)}'";
            return true;
        }

        var typeConverter = GetConverterAttributeType(root);

        if (typeConverter is not null && !IsExactJsonStringEnumConverter(typeConverter, out _))
        {
            reason =
                $"'{TypeDisplay.Readable(root)}' declares [JsonConverter(typeof({TypeDisplay.Readable(typeConverter)}))]";
            return true;
        }

        reason = "";
        return false;
    }

    private JsonObjectShape ExpandObject(ITypeSymbol type, int depth, string pathDisplay)
    {
        var identity = TypeDisplay.Identity(type);

        if (!_ancestors.Add(type))
        {
            ReportOnce(
                MappingDiagnostics.JsonSchemaLimitReached,
                $"cycle:{identity}",
                _columnDescription,
                pathDisplay,
                $"recursive type cycle on '{TypeDisplay.Readable(type)}'"
            );

            return new JsonObjectShape(identity, default);
        }

        try
        {
            if (depth >= MaxDepth)
            {
                if (!_depthLimitReported)
                {
                    _depthLimitReported = true;

                    ReportOnce(
                        MappingDiagnostics.JsonSchemaLimitReached,
                        $"depth:{pathDisplay}",
                        _columnDescription,
                        pathDisplay,
                        $"maximum nesting depth of {MaxDepth} reached"
                    );
                }

                return new JsonObjectShape(identity, default);
            }

            if (_expandedInstances >= MaxExpandedInstances)
            {
                if (!_instanceLimitReported)
                {
                    _instanceLimitReported = true;

                    ReportOnce(
                        MappingDiagnostics.JsonSchemaLimitReached,
                        $"cap:{pathDisplay}",
                        _columnDescription,
                        pathDisplay,
                        $"maximum expanded instance cap of {MaxExpandedInstances} reached"
                    );
                }

                return new JsonObjectShape(identity, default);
            }

            _expandedInstances++;

            CheckPolymorphic(type);

            var serializable = CollectSerializableMembers(type);
            var wireNames = new Dictionary<string, string>(StringComparer.Ordinal);
            var emittedMembers = new List<JsonMemberShape>();
            var emittedMemberSources = new List<(string MemberName, string Source)>();

            foreach (var candidate in serializable)
            {
                var memberDisplay = $"{TypeDisplay.Readable(type)}.{candidate.Name}";
                var ignore = ReadIgnoreCondition(candidate.Symbol, memberDisplay);

                if (ignore is IgnoreAlways or IgnoreWhenWriting)
                {
                    continue;
                }

                if (HasAttribute(candidate.Symbol, SerializationNamespace, ExtensionDataAttribute))
                {
                    ReportOnce(
                        MappingDiagnostics.DynamicJsonShape,
                        $"ext:{identity}:{candidate.Name}",
                        _columnDescription,
                        $"[JsonExtensionData] on '{memberDisplay}'"
                    );

                    continue;
                }

                var wireName = ReadWireName(candidate.Symbol, candidate.Name, memberDisplay);

                if (wireNames.TryGetValue(wireName, out var earlier))
                {
                    ReportOnce(
                        MappingDiagnostics.DuplicateJsonWireName,
                        $"dup:{identity}:{wireName}:{earlier}:{memberDisplay}",
                        _columnDescription,
                        wireName,
                        earlier,
                        memberDisplay
                    );

                    continue;
                }

                wireNames.Add(wireName, memberDisplay);

                var effectiveIgnore = ignore ?? _options.DefaultIgnoreCondition;

                if (
                    effectiveIgnore == IgnoreWhenWritingDefault
                    && IsNonNullableValueType(candidate.Type)
                )
                {
                    ReportOnce(
                        MappingDiagnostics.JsonDefaultValueOmitted,
                        $"default:{identity}:{candidate.Name}",
                        _columnDescription,
                        TypeDisplay.Readable(candidate.Type),
                        memberDisplay
                    );
                }

                var memberConverter = GetConverterAttributeType(candidate.Symbol);

                var childShape = ExpandNode(
                    candidate.Type,
                    depth + 1,
                    $"{pathDisplay}.{candidate.Name}",
                    memberConverter,
                    allowStringEnumFromContext: _options.UseStringEnumConverter
                );

                if (childShape is null)
                {
                    continue;
                }

                emittedMembers.Add(new JsonMemberShape(candidate.Name, wireName, childShape));
                emittedMemberSources.Add((candidate.Name, memberDisplay));
            }

            var enclosingClassName = GeneratedNameConflicts.JsonDescriptorBaseClassName(
                _columnCriteriaName,
                identity,
                isRoot: depth == 0
            );

            foreach (
                var conflict in GeneratedNameConflicts.JsonMemberConflicts(
                    enclosingClassName,
                    emittedMemberSources
                )
            )
            {
                ReportOnce(
                    MappingDiagnostics.JsonDescriptorMemberConflict,
                    $"conflict:{identity}:{conflict.MemberName}:{conflict.Source}",
                    conflict.MemberName,
                    enclosingClassName,
                    conflict.Source,
                    conflict.Against
                );
            }

            return new JsonObjectShape(identity, EquatableArray.From(emittedMembers));
        }
        finally
        {
            _ancestors.Remove(type);
        }
    }

    private JsonNodeShape? ExpandNode(
        ITypeSymbol rawType,
        int depth,
        string memberPath,
        ITypeSymbol? memberConverter,
        bool allowStringEnumFromContext
    )
    {
        var type = UnwrapNullable(rawType);

        if (type.TypeKind == TypeKind.Error)
        {
            return null;
        }

        if (!TypeAccessibility.IsVisibleToGeneratedCode(type))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"hidden:{TypeDisplay.Identity(type)}",
                _columnDescription,
                memberPath,
                TypeDisplay.Readable(type),
                "the nested type is not visible to generated code"
            );

            return null;
        }

        var converter = memberConverter ?? GetConverterAttributeType(type);

        if (converter is not null)
        {
            if (IsExactJsonStringEnumConverter(converter, out _))
            {
                if (type.TypeKind == TypeKind.Enum)
                {
                    return ReadStringEnum((INamedTypeSymbol)type, memberPath);
                }
            }
            else if (IsSubtypeOfJsonStringEnumConverter(converter))
            {
                ReportOnce(
                    MappingDiagnostics.UnsupportedJsonStringEnum,
                    $"sub-enum-conv:{memberPath}:{TypeDisplay.Identity(converter)}",
                    _columnDescription,
                    TypeDisplay.Readable(type),
                    $"converter '{TypeDisplay.Readable(converter)}' cannot be evaluated statically"
                );

                return null;
            }
            else
            {
                ReportOnce(
                    MappingDiagnostics.UninferableJsonConverter,
                    $"conv:{memberPath}:{TypeDisplay.Identity(converter)}",
                    _columnDescription,
                    $"'{memberPath}' uses custom converter '{TypeDisplay.Readable(converter)}'"
                );

                return null;
            }
        }

        if (_customConverterTargets.Contains(type))
        {
            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"ctx-conv:{memberPath}:{TypeDisplay.Identity(type)}",
                _columnDescription,
                $"the context registers a custom converter for '{TypeDisplay.Readable(type)}'"
            );

            return null;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            return JsonTextShape.Instance;
        }

        if (TryGetScalarShape(type) is { } scalar)
        {
            return scalar;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            var enumType = (INamedTypeSymbol)type;
            var useString =
                allowStringEnumFromContext || _stringEnumConverterTargets.Contains(enumType);

            return useString
                ? ReadStringEnum(enumType, memberPath)
                : ReadNumericEnum(enumType, memberPath);
        }

        if (TryGetDictionaryTypes(type, out var keyType, out var valueType))
        {
            if (keyType.SpecialType != SpecialType.System_String)
            {
                ReportOnce(
                    MappingDiagnostics.UnsupportedJsonLeafType,
                    $"dict-key:{memberPath}",
                    _columnDescription,
                    memberPath,
                    TypeDisplay.Readable(type),
                    "dictionary keys are not string"
                );

                return null;
            }

            var entry = ExpandNode(
                valueType,
                depth + 1,
                $"{memberPath}.Entry",
                memberConverter: null,
                allowStringEnumFromContext: _options.UseStringEnumConverter
            );

            return entry is null ? null : new JsonDictionaryShape(entry);
        }

        if (IsStringCollection(type))
        {
            return JsonStringArrayShape.Instance;
        }

        if (IsUnsupportedLeafType(type, out var unsupportedReason))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"leaf:{memberPath}:{TypeDisplay.Identity(type)}",
                _columnDescription,
                memberPath,
                TypeDisplay.Readable(type),
                unsupportedReason
            );

            return null;
        }

        if (IsAnyCollection(type))
        {
            return null;
        }

        if (
            type.TypeKind is TypeKind.Interface or TypeKind.Delegate or TypeKind.TypeParameter
            || type.SpecialType == SpecialType.System_Object
        )
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"kind:{memberPath}:{TypeDisplay.Identity(type)}",
                _columnDescription,
                memberPath,
                TypeDisplay.Readable(type),
                "the type has no statically known object shape"
            );

            return null;
        }

        return ExpandObject(type, depth, memberPath);
    }

    private static JsonScalarShape? TryGetScalarShape(ITypeSymbol type) =>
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

    private JsonScalarShape? ReadNumericEnum(INamedTypeSymbol enumType, string memberPath)
    {
        var underlying = enumType.EnumUnderlyingType?.SpecialType switch
        {
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 => ((
                JsonScalarKind Kind,
                string BindType
            )?)
                (JsonScalarKind.Int16, "short"),
            SpecialType.System_UInt16 or SpecialType.System_Int32 => ((
                JsonScalarKind Kind,
                string BindType
            )?)
                (JsonScalarKind.Int32, "int"),
            SpecialType.System_UInt32 or SpecialType.System_Int64 => ((
                JsonScalarKind Kind,
                string BindType
            )?)
                (JsonScalarKind.Int64, "long"),
            _ => null,
        };

        if (underlying is not { } target)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"ulong-enum:{memberPath}:{TypeDisplay.Identity(enumType)}",
                _columnDescription,
                memberPath,
                TypeDisplay.Readable(enumType),
                "ulong enums exceed PostgreSQL integer range"
            );

            return null;
        }

        _allExposedTypesArePublic &= IsPublicType(enumType);

        return new JsonScalarShape(TypeDisplay.Qualified(enumType), target.Kind, target.BindType);
    }

    private JsonStringEnumShape? ReadStringEnum(INamedTypeSymbol enumType, string memberPath)
    {
        var display = TypeDisplay.Readable(enumType);

        if (IsFlagsEnum(enumType))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"flags:{TypeDisplay.Identity(enumType)}",
                _columnDescription,
                display,
                "[Flags] enums serialize as comma-separated strings"
            );

            return null;
        }

        var members = new List<JsonEnumMember>();
        var wireNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenValues = new HashSet<object>();
        var hasDuplicateValues = false;

        foreach (var field in enumType.GetMembers().OfType<IFieldSymbol>())
        {
            if (!field.HasConstantValue || field.ConstantValue is null)
            {
                continue;
            }

            var wireName = ReadEnumMemberWireName(field, display);

            if (wireNames.TryGetValue(wireName, out var earlier))
            {
                ReportOnce(
                    MappingDiagnostics.DuplicateJsonWireName,
                    $"dup-enum:{TypeDisplay.Identity(enumType)}:{wireName}:{earlier}:{field.Name}",
                    _columnDescription,
                    wireName,
                    $"{display}.{earlier}",
                    $"{display}.{field.Name}"
                );

                continue;
            }

            wireNames.Add(wireName, field.Name);

            if (!seenValues.Add(field.ConstantValue))
            {
                hasDuplicateValues = true;
            }

            members.Add(new JsonEnumMember(field.Name, wireName));
        }

        if (members.Count == 0)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"empty-enum:{TypeDisplay.Identity(enumType)}",
                _columnDescription,
                display,
                "the enum declares no members"
            );

            return null;
        }

        if (hasDuplicateValues)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"dup-val-enum:{TypeDisplay.Identity(enumType)}",
                _columnDescription,
                display,
                "multiple enum members share the same underlying value"
            );

            return null;
        }

        _allExposedTypesArePublic &= IsPublicType(enumType);

        return new JsonStringEnumShape(
            TypeDisplay.Qualified(enumType),
            EquatableArray.From(members)
        );
    }

    private string ReadEnumMemberWireName(IFieldSymbol field, string enumDisplay)
    {
        var attribute = FindAttribute(field, SerializationNamespace, StringEnumMemberNameAttribute);

        if (attribute is null)
        {
            return field.Name;
        }

        if (
            attribute.ConstructorArguments.Length != 1
            || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Error
            || attribute.ConstructorArguments[0].Value is not string name
        )
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"enum-attr:{enumDisplay}.{field.Name}",
                _columnDescription,
                $"{enumDisplay}.{field.Name}",
                "[JsonStringEnumMemberName] must take a non-null compile-time string constant"
            );

            return field.Name;
        }

        if (name.IndexOf('\0') >= 0)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"enum-nul:{enumDisplay}.{field.Name}",
                _columnDescription,
                $"{enumDisplay}.{field.Name}",
                "JSON enum member name must not contain a NUL ('\\0') character"
            );

            return field.Name;
        }

        return name;
    }

    private string ReadWireName(ISymbol member, string memberName, string memberDisplay)
    {
        var attribute = FindAttribute(member, SerializationNamespace, PropertyNameAttribute);

        if (attribute is null)
        {
            return ApplyNamingPolicy(memberName, _options.PropertyNamingPolicy);
        }

        if (
            attribute.ConstructorArguments.Length != 1
            || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Error
            || attribute.ConstructorArguments[0].Value is not string name
        )
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"prop-attr:{memberDisplay}",
                _columnDescription,
                memberDisplay,
                "[JsonPropertyName] must take a non-null compile-time string constant"
            );

            return ApplyNamingPolicy(memberName, _options.PropertyNamingPolicy);
        }

        if (name.IndexOf('\0') >= 0)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"prop-nul:{memberDisplay}",
                _columnDescription,
                memberDisplay,
                "JSON property name must not contain a NUL ('\\0') character"
            );

            return ApplyNamingPolicy(memberName, _options.PropertyNamingPolicy);
        }

        return name;
    }

    private int? ReadIgnoreCondition(ISymbol member, string memberDisplay)
    {
        var attribute = FindAttribute(member, SerializationNamespace, IgnoreAttribute);

        if (attribute is null)
        {
            return null;
        }

        foreach (var named in attribute.NamedArguments)
        {
            if (named.Key != "Condition")
            {
                continue;
            }

            if (named.Value.Kind == TypedConstantKind.Error || named.Value.Value is not int value)
            {
                ReportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"ignore-attr:{memberDisplay}",
                    _columnDescription,
                    memberDisplay,
                    "[JsonIgnore(Condition = ...)] must be a compile-time constant"
                );

                return IgnoreNever;
            }

            return value;
        }

        return IgnoreAlways;
    }

    private void CheckPolymorphic(ITypeSymbol type)
    {
        var isPolymorphic =
            HasAttribute(type, SerializationNamespace, PolymorphicAttribute)
            || HasAttribute(type, SerializationNamespace, DerivedTypeAttribute);

        if (!isPolymorphic)
        {
            return;
        }

        ReportOnce(
            MappingDiagnostics.DynamicJsonShape,
            $"poly:{TypeDisplay.Identity(type)}",
            _columnDescription,
            $"[JsonPolymorphic] / [JsonDerivedType] on '{TypeDisplay.Readable(type)}'"
        );
    }

    private List<MemberCandidate> CollectSerializableMembers(ITypeSymbol type)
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

                    var getterAccessible =
                        property.GetMethod is not null
                        && (
                            property.GetMethod.DeclaredAccessibility == Accessibility.Public
                            || (
                                property.DeclaredAccessibility == Accessibility.Public && hasInclude
                            )
                        );

                    if (!getterAccessible)
                    {
                        continue;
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

                    var hasInclude = HasAttribute(field, SerializationNamespace, IncludeAttribute);

                    if (!_options.IncludeFields && !hasInclude)
                    {
                        continue;
                    }

                    result.Add(new MemberCandidate(field, field.Name, field.Type));
                }
            }
        }

        return result;
    }

    private static bool IsUnsupportedLeafType(ITypeSymbol type, out string reason)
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
                case "Half":
                case "Int128":
                case "UInt128":
                    reason = $"{type.Name} has no typed jsonb comparison descriptor";
                    return true;
            }
        }

        if (ns == JsonNamespace && type.Name == "JsonElement")
        {
            reason = "JsonElement has no statically known scalar shape";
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

    private static bool IsByteArray(ITypeSymbol type) =>
        type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte };

    private static bool IsNonNullableValueType(ITypeSymbol type) =>
        type.IsValueType && type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

    private static bool IsPublicType(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => IsPublicType(array.ElementType),
            INamedTypeSymbol named => named.DeclaredAccessibility == Accessibility.Public
                && (named.ContainingType is null || IsPublicType(named.ContainingType))
                && named.TypeArguments.All(IsPublicType),
            _ => type.SpecialType != SpecialType.None,
        };

    private static bool TryGetDictionaryTypes(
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

    private static bool IsStringCollection(ITypeSymbol type)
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

    private static bool IsAnyCollection(ITypeSymbol type) =>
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

    private static bool IsFlagsEnum(INamedTypeSymbol enumType) =>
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

    private static ITypeSymbol? GetConverterAttributeType(ISymbol symbol)
    {
        var attribute = FindAttribute(symbol, SerializationNamespace, ConverterAttribute);

        if (
            attribute is null
            || attribute.ConstructorArguments.Length != 1
            || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Error
        )
        {
            return null;
        }

        return attribute.ConstructorArguments[0].Value as ITypeSymbol;
    }

    private static bool IsExactJsonStringEnumConverter(
        ITypeSymbol type,
        out ITypeSymbol? targetEnum
    )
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

    private static bool IsSubtypeOfJsonStringEnumConverter(ITypeSymbol type)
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

    private static bool TryGetGenericConverterTarget(ITypeSymbol type, out ITypeSymbol target)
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

    private static bool InheritsFrom(ITypeSymbol type, string ns, string name)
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

    private static bool HasAttribute(ISymbol symbol, string ns, string name) =>
        FindAttribute(symbol, ns, name) is not null;

    private static AttributeData? FindAttribute(ISymbol symbol, string ns, string name) =>
        symbol
            .GetAttributes()
            .FirstOrDefault(attribute =>
                attribute.AttributeClass is { } attributeClass
                && attributeClass.Name == name
                && attributeClass.ContainingNamespace?.ToDisplayString() == ns
            );

    private void ReportOnce(DiagnosticDescriptor descriptor, string key, params string[] arguments)
    {
        if (_reportedDiagnostics.Add(key))
        {
            _report(descriptor, _site, arguments);
        }
    }

    private static string ConvertCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name) || !char.IsUpper(name[0]))
        {
            return name;
        }

        var chars = name.ToCharArray();

        for (var i = 0; i < chars.Length; i++)
        {
            if (i == 1 && !char.IsUpper(chars[i]))
            {
                break;
            }

            var hasNext = i + 1 < chars.Length;

            if (i > 0 && hasNext && !char.IsUpper(chars[i + 1]))
            {
                if (chars[i + 1] == ' ')
                {
                    chars[i] = char.ToLowerInvariant(chars[i]);
                }

                break;
            }

            chars[i] = char.ToLowerInvariant(chars[i]);
        }

        return new string(chars);
    }

    private static string ConvertSeparator(string name, char separator, bool upper)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        var builder = new StringBuilder(name.Length + 4);
        var state = SeparatorState.NotStarted;

        for (var i = 0; i < name.Length; i++)
        {
            var current = name[i];
            var category = CharUnicodeInfo.GetUnicodeCategory(current);

            switch (category)
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                    if (
                        state
                            is SeparatorState.LowercaseLetterOrDigit
                                or SeparatorState.SpaceSeparator
                        || (
                            state == SeparatorState.UppercaseLetter
                            && i + 1 < name.Length
                            && CharUnicodeInfo.GetUnicodeCategory(name[i + 1])
                                == UnicodeCategory.LowercaseLetter
                        )
                    )
                    {
                        builder.Append(separator);
                    }

                    builder.Append(
                        upper ? char.ToUpperInvariant(current) : char.ToLowerInvariant(current)
                    );
                    state = SeparatorState.UppercaseLetter;
                    break;

                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.DecimalDigitNumber:
                    if (state == SeparatorState.SpaceSeparator)
                    {
                        builder.Append(separator);
                    }

                    builder.Append(
                        upper ? char.ToUpperInvariant(current) : char.ToLowerInvariant(current)
                    );
                    state = SeparatorState.LowercaseLetterOrDigit;
                    break;

                case UnicodeCategory.SpaceSeparator:
                    if (state != SeparatorState.NotStarted)
                    {
                        state = SeparatorState.SpaceSeparator;
                    }

                    break;

                default:
                    builder.Append(current);
                    state = SeparatorState.NotStarted;
                    break;
            }
        }

        return builder.ToString();
    }

    private enum SeparatorState
    {
        NotStarted,
        UppercaseLetter,
        LowercaseLetterOrDigit,
        SpaceSeparator,
    }

    private readonly record struct ContextOptions(
        int PropertyNamingPolicy,
        int DefaultIgnoreCondition,
        bool IncludeFields,
        bool UseStringEnumConverter,
        bool StopsRootInference
    );

    private readonly record struct MemberCandidate(ISymbol Symbol, string Name, ITypeSymbol Type);
}
