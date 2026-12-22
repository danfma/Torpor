using System;
using System.Collections.Generic;
using System.Linq;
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

    private readonly Action<DiagnosticDescriptor, SyntaxNode, string[]> _report;
    private readonly SyntaxNode _site;
    private readonly string _columnDescription;
    private readonly string _columnCriteriaName;
    private readonly HashSet<ITypeSymbol> _ancestors = new(SymbolEqualityComparer.Default);
    private readonly HashSet<string> _reportedDiagnostics = new(StringComparer.Ordinal);

    private JsonContextOptions _options = JsonContextOptions.Default();
    private int _expandedInstances;
    private bool _depthLimitReported;
    private bool _instanceLimitReported;
    private bool _allExposedTypesArePublic = true;

    private JsonbSchemaReader(
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
        SyntaxNode site,
        string columnDescription,
        string columnCriteriaName,
        bool isDocumentPublic
    )
    {
        _report = report;
        _site = site;
        _columnDescription = columnDescription;
        _columnCriteriaName = columnCriteriaName;
        _allExposedTypesArePublic = isDocumentPublic;
    }

    private JsonbSchema ReadFromContext(ITypeSymbol document, INamedTypeSymbol context)
    {
        _options = JsonContextOptionsReader.Read(context, _columnDescription, ReportOnce);

        if (_options.StopsRootInference)
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        var unwrapped = JsonClrTypeInspector.UnwrapNullable(document);

        if (unwrapped.TypeKind == TypeKind.Error)
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (RootConverterBlocksInference(unwrapped))
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (
            JsonClrTypeInspector.TryGetDictionaryTypes(
                unwrapped,
                out var keyType,
                out var valueType
            )
        )
        {
            return ReadRootDictionary(unwrapped, keyType, valueType);
        }

        if (JsonClrTypeInspector.IsStringCollection(unwrapped))
        {
            return new JsonbSchema(JsonRootKind.StringArray, null, null, _allExposedTypesArePublic);
        }

        if (JsonClrTypeInspector.IsUnsupportedLeafType(unwrapped, out var unsupportedReason))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"root-leaf:{TypeDisplay.Identity(unwrapped)}",
                [
                    _columnDescription,
                    _columnCriteriaName,
                    TypeDisplay.Readable(unwrapped),
                    unsupportedReason,
                ]
            );

            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (JsonClrTypeInspector.IsAnyCollection(unwrapped))
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (
            unwrapped.SpecialType == SpecialType.System_String
            || JsonClrTypeInspector.TryGetScalarShape(unwrapped) is not null
            || unwrapped.TypeKind == TypeKind.Enum
        )
        {
            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        if (JsonClrTypeInspector.IsNonObjectShapeKind(unwrapped))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"root-kind:{TypeDisplay.Identity(unwrapped)}",
                [
                    _columnDescription,
                    _columnCriteriaName,
                    TypeDisplay.Readable(unwrapped),
                    "the type has no statically known object shape",
                ]
            );

            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        var rootObject = ExpandObject(unwrapped, depth: 0, pathDisplay: _columnCriteriaName);

        return new JsonbSchema(JsonRootKind.Object, rootObject, null, _allExposedTypesArePublic);
    }

    private JsonbSchema ReadRootDictionary(
        ITypeSymbol dictionaryType,
        ITypeSymbol keyType,
        ITypeSymbol valueType
    )
    {
        if (keyType.SpecialType != SpecialType.System_String)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"dict-key:{TypeDisplay.Identity(dictionaryType)}",
                [
                    _columnDescription,
                    _columnCriteriaName,
                    TypeDisplay.Readable(dictionaryType),
                    "dictionary keys are not string",
                ]
            );

            return JsonbSchema.Opaque(_allExposedTypesArePublic);
        }

        var entry = ExpandDictionaryEntry(
            dictionaryType,
            valueType,
            depth: 0,
            pathDisplay: _columnCriteriaName
        );

        return entry is null
            ? new JsonbSchema(JsonRootKind.Object, null, null, _allExposedTypesArePublic)
            : new JsonbSchema(
                JsonRootKind.StringDictionary,
                null,
                entry,
                _allExposedTypesArePublic
            );
    }

    private bool RootConverterBlocksInference(ITypeSymbol root)
    {
        var identity = TypeDisplay.Identity(root);

        if (_options.CustomConverterTargets.Contains(root))
        {
            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"root:{identity}",
                [
                    _columnDescription,
                    $"the context registers a custom converter for '{TypeDisplay.Readable(root)}'",
                ]
            );

            return true;
        }

        var match = JsonClrTypeInspector.InspectConverterAttribute(root);

        switch (match.Kind)
        {
            case ConverterAttributeKind.None:
                return false;

            case ConverterAttributeKind.InvalidArgument:
                ReportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"root-conv-err:{identity}",
                    [
                        _columnDescription,
                        TypeDisplay.Readable(root),
                        "[JsonConverter] must take a valid converter type",
                    ]
                );

                return true;

            case ConverterAttributeKind.CustomSubclass:
                ReportOnce(
                    MappingDiagnostics.UninferableJsonConverter,
                    $"root-conv-sub:{identity}",
                    [
                        _columnDescription,
                        $"'{TypeDisplay.Readable(root)}' declares custom converter attribute '[{match.DisplayName}]'",
                    ]
                );

                return true;

            case ConverterAttributeKind.ExplicitType when match.ConverterType is { } converter:
                if (
                    JsonClrTypeInspector.IsExactJsonStringEnumConverter(
                        converter,
                        out var targetEnum
                    )
                    && root.TypeKind == TypeKind.Enum
                    && (
                        targetEnum is null
                        || SymbolEqualityComparer.Default.Equals(
                            JsonClrTypeInspector.UnwrapNullable(targetEnum),
                            root
                        )
                    )
                )
                {
                    return false;
                }

                ReportOnce(
                    MappingDiagnostics.UninferableJsonConverter,
                    $"root:{identity}",
                    [
                        _columnDescription,
                        $"'{TypeDisplay.Readable(root)}' declares [JsonConverter(typeof({TypeDisplay.Readable(converter)}))]",
                    ]
                );

                return true;

            default:
                return false;
        }
    }

    private JsonNodeShape? ExpandDictionaryEntry(
        ITypeSymbol dictionaryType,
        ITypeSymbol valueType,
        int depth,
        string pathDisplay
    )
    {
        var identity = TypeDisplay.Identity(dictionaryType);

        if (!TryEnterContainer(dictionaryType, identity, depth, pathDisplay))
        {
            return null;
        }

        try
        {
            return ExpandNode(
                valueType,
                depth + 1,
                $"{pathDisplay}.Entry",
                new ConverterAttributeMatch(ConverterAttributeKind.None, null, null),
                allowStringEnumFromContext: _options.UseStringEnumConverter
            );
        }
        finally
        {
            _ancestors.Remove(dictionaryType);
        }
    }

    private JsonObjectShape ExpandObject(ITypeSymbol type, int depth, string pathDisplay)
    {
        var identity = TypeDisplay.Identity(type);

        if (!TryEnterContainer(type, identity, depth, pathDisplay))
        {
            return new JsonObjectShape(identity, default);
        }

        try
        {
            CheckPolymorphic(type);

            var serializable = JsonClrTypeInspector.CollectSerializableMembers(type, _options);
            var wireNames = new Dictionary<string, string>(StringComparer.Ordinal);
            var emittedMembers = new List<JsonMemberShape>();
            var emittedMemberSources = new List<(string MemberName, string Source)>();

            foreach (var candidate in serializable)
            {
                var ownerType = candidate.Symbol.ContainingType ?? type;
                var memberDisplay = $"{TypeDisplay.Readable(ownerType)}.{candidate.Name}";
                var ignore = ReadIgnoreCondition(candidate.Symbol, memberDisplay);

                if (ignore is JsonIgnoreConditionKind.Always or JsonIgnoreConditionKind.WhenWriting)
                {
                    continue;
                }

                if (
                    JsonClrTypeInspector.HasAttribute(
                        candidate.Symbol,
                        JsonClrTypeInspector.SerializationNamespace,
                        JsonClrTypeInspector.ExtensionDataAttribute
                    )
                )
                {
                    ReportOnce(
                        MappingDiagnostics.DynamicJsonShape,
                        $"ext:{identity}:{memberDisplay}",
                        [_columnDescription, $"[JsonExtensionData] on '{memberDisplay}'"]
                    );

                    continue;
                }

                var wireName = ReadWireName(candidate.Symbol, candidate.Name, memberDisplay);

                if (wireNames.TryGetValue(wireName, out var earlier))
                {
                    ReportOnce(
                        MappingDiagnostics.DuplicateJsonWireName,
                        $"dup:{identity}:{wireName}:{earlier}:{memberDisplay}",
                        [_columnDescription, wireName, earlier, memberDisplay]
                    );

                    continue;
                }

                wireNames.Add(wireName, memberDisplay);

                var effectiveIgnore = ignore ?? _options.DefaultIgnoreCondition;

                if (
                    effectiveIgnore == JsonIgnoreConditionKind.WhenWritingDefault
                    && JsonClrTypeInspector.IsNonNullableValueType(candidate.Type)
                )
                {
                    ReportOnce(
                        MappingDiagnostics.JsonDefaultValueOmitted,
                        $"default:{identity}:{memberDisplay}",
                        [_columnDescription, TypeDisplay.Readable(candidate.Type), memberDisplay]
                    );
                }

                var memberConverter = JsonClrTypeInspector.InspectConverterAttribute(
                    candidate.Symbol
                );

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
                    [conflict.MemberName, enclosingClassName, conflict.Source, conflict.Against]
                );
            }

            return new JsonObjectShape(identity, EquatableArray.From(emittedMembers));
        }
        finally
        {
            _ancestors.Remove(type);
        }
    }

    private bool TryEnterContainer(ITypeSymbol type, string identity, int depth, string pathDisplay)
    {
        if (!_ancestors.Add(type))
        {
            ReportOnce(
                MappingDiagnostics.JsonSchemaLimitReached,
                $"cycle:{identity}",
                [
                    _columnDescription,
                    pathDisplay,
                    $"recursive type cycle on '{TypeDisplay.Readable(type)}'",
                ]
            );

            return false;
        }

        if (depth >= MaxDepth)
        {
            _ancestors.Remove(type);

            if (!_depthLimitReported)
            {
                _depthLimitReported = true;

                ReportOnce(
                    MappingDiagnostics.JsonSchemaLimitReached,
                    $"depth:{pathDisplay}",
                    [
                        _columnDescription,
                        pathDisplay,
                        $"maximum nesting depth of {MaxDepth} reached",
                    ]
                );
            }

            return false;
        }

        if (_expandedInstances >= MaxExpandedInstances)
        {
            _ancestors.Remove(type);

            if (!_instanceLimitReported)
            {
                _instanceLimitReported = true;

                ReportOnce(
                    MappingDiagnostics.JsonSchemaLimitReached,
                    $"cap:{pathDisplay}",
                    [
                        _columnDescription,
                        pathDisplay,
                        $"maximum expanded instance cap of {MaxExpandedInstances} reached",
                    ]
                );
            }

            return false;
        }

        _expandedInstances++;
        return true;
    }

    private JsonNodeShape? ExpandNode(
        ITypeSymbol rawType,
        int depth,
        string memberPath,
        ConverterAttributeMatch memberConverter,
        bool allowStringEnumFromContext
    )
    {
        var type = JsonClrTypeInspector.UnwrapNullable(rawType);

        if (type.TypeKind == TypeKind.Error)
        {
            return null;
        }

        if (!TypeAccessibility.IsVisibleToGeneratedCode(type))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"hidden:{TypeDisplay.Identity(type)}",
                [
                    _columnDescription,
                    memberPath,
                    TypeDisplay.Readable(type),
                    "the nested type is not visible to generated code",
                ]
            );

            return null;
        }

        var converterMatch =
            memberConverter.Kind != ConverterAttributeKind.None
                ? memberConverter
                : JsonClrTypeInspector.InspectConverterAttribute(type);

        if (converterMatch.Kind != ConverterAttributeKind.None)
        {
            return ExpandConvertedNode(type, memberPath, converterMatch);
        }

        if (_options.CustomConverterTargets.Contains(type))
        {
            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"ctx-conv:{memberPath}:{TypeDisplay.Identity(type)}",
                [
                    _columnDescription,
                    $"the context registers a custom converter for '{TypeDisplay.Readable(type)}'",
                ]
            );

            return null;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            return JsonTextShape.Instance;
        }

        if (JsonClrTypeInspector.TryGetScalarShape(type) is { } scalar)
        {
            return scalar;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            var enumType = (INamedTypeSymbol)type;
            var useString =
                allowStringEnumFromContext
                || _options.StringEnumConverterTargets.Contains(enumType);

            return useString ? ReadStringEnum(enumType) : ReadNumericEnum(enumType, memberPath);
        }

        if (JsonClrTypeInspector.TryGetDictionaryTypes(type, out var keyType, out var valueType))
        {
            return ExpandNestedDictionary(type, keyType, valueType, depth, memberPath);
        }

        if (JsonClrTypeInspector.IsStringCollection(type))
        {
            return JsonStringArrayShape.Instance;
        }

        if (JsonClrTypeInspector.IsUnsupportedLeafType(type, out var unsupportedReason))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"leaf:{memberPath}:{TypeDisplay.Identity(type)}",
                [_columnDescription, memberPath, TypeDisplay.Readable(type), unsupportedReason]
            );

            return null;
        }

        if (JsonClrTypeInspector.IsAnyCollection(type))
        {
            return null;
        }

        if (JsonClrTypeInspector.IsNonObjectShapeKind(type))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"kind:{memberPath}:{TypeDisplay.Identity(type)}",
                [
                    _columnDescription,
                    memberPath,
                    TypeDisplay.Readable(type),
                    "the type has no statically known object shape",
                ]
            );

            return null;
        }

        return ExpandObject(type, depth, memberPath);
    }

    private JsonStringEnumShape? ExpandConvertedNode(
        ITypeSymbol type,
        string memberPath,
        ConverterAttributeMatch match
    )
    {
        if (match.Kind == ConverterAttributeKind.InvalidArgument)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"conv-err:{memberPath}",
                [_columnDescription, memberPath, "[JsonConverter] must take a valid converter type"]
            );

            return null;
        }

        if (match.Kind == ConverterAttributeKind.CustomSubclass)
        {
            ReportOnce(
                MappingDiagnostics.UninferableJsonConverter,
                $"conv-sub:{memberPath}:{match.DisplayName}",
                [
                    _columnDescription,
                    $"'{memberPath}' uses custom converter attribute '[{match.DisplayName}]'",
                ]
            );

            return null;
        }

        var converter = match.ConverterType!;

        if (JsonClrTypeInspector.IsExactJsonStringEnumConverter(converter, out var targetEnum))
        {
            if (type.TypeKind != TypeKind.Enum)
            {
                ReportOnce(
                    MappingDiagnostics.UninferableJsonConverter,
                    $"conv:{memberPath}:{TypeDisplay.Identity(converter)}",
                    [
                        _columnDescription,
                        $"'{memberPath}' uses converter '{TypeDisplay.Readable(converter)}' on non-enum type '{TypeDisplay.Readable(type)}'",
                    ]
                );

                return null;
            }

            if (
                targetEnum is not null
                && !SymbolEqualityComparer.Default.Equals(
                    JsonClrTypeInspector.UnwrapNullable(targetEnum),
                    type
                )
            )
            {
                ReportOnce(
                    MappingDiagnostics.UnsupportedJsonStringEnum,
                    $"mismatch-enum-conv:{memberPath}:{TypeDisplay.Identity(converter)}",
                    [
                        _columnDescription,
                        TypeDisplay.Readable(type),
                        $"converter '{TypeDisplay.Readable(converter)}' targets '{TypeDisplay.Readable(targetEnum)}', not '{TypeDisplay.Readable(type)}'",
                    ]
                );

                return null;
            }

            return ReadStringEnum((INamedTypeSymbol)type);
        }

        if (JsonClrTypeInspector.IsSubtypeOfJsonStringEnumConverter(converter))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"sub-enum-conv:{memberPath}:{TypeDisplay.Identity(converter)}",
                [
                    _columnDescription,
                    TypeDisplay.Readable(type),
                    $"converter '{TypeDisplay.Readable(converter)}' cannot be evaluated statically",
                ]
            );

            return null;
        }

        ReportOnce(
            MappingDiagnostics.UninferableJsonConverter,
            $"conv:{memberPath}:{TypeDisplay.Identity(converter)}",
            [
                _columnDescription,
                $"'{memberPath}' uses custom converter '{TypeDisplay.Readable(converter)}'",
            ]
        );

        return null;
    }

    private JsonNodeShape? ExpandNestedDictionary(
        ITypeSymbol dictionaryType,
        ITypeSymbol keyType,
        ITypeSymbol valueType,
        int depth,
        string memberPath
    )
    {
        if (keyType.SpecialType != SpecialType.System_String)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"dict-key:{memberPath}",
                [
                    _columnDescription,
                    memberPath,
                    TypeDisplay.Readable(dictionaryType),
                    "dictionary keys are not string",
                ]
            );

            return null;
        }

        var entry = ExpandDictionaryEntry(dictionaryType, valueType, depth, memberPath);

        return entry is null
            ? new JsonObjectShape(TypeDisplay.Identity(dictionaryType), default)
            : new JsonDictionaryShape(entry);
    }

    private JsonScalarShape? ReadNumericEnum(INamedTypeSymbol enumType, string memberPath)
    {
        if (JsonClrTypeInspector.TryGetNumericEnumStorage(enumType) is not { } target)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonLeafType,
                $"ulong-enum:{memberPath}:{TypeDisplay.Identity(enumType)}",
                [
                    _columnDescription,
                    memberPath,
                    TypeDisplay.Readable(enumType),
                    "ulong enums exceed PostgreSQL integer range",
                ]
            );

            return null;
        }

        _allExposedTypesArePublic &= JsonClrTypeInspector.IsPublicType(enumType);

        return new JsonScalarShape(TypeDisplay.Qualified(enumType), target.Kind, target.BindType);
    }

    private JsonStringEnumShape? ReadStringEnum(INamedTypeSymbol enumType)
    {
        var display = TypeDisplay.Readable(enumType);

        if (JsonClrTypeInspector.IsFlagsEnum(enumType))
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"flags:{TypeDisplay.Identity(enumType)}",
                [_columnDescription, display, "[Flags] enums serialize as comma-separated strings"]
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
                    [
                        _columnDescription,
                        wireName,
                        $"{display}.{earlier}",
                        $"{display}.{field.Name}",
                    ]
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
                [_columnDescription, display, "the enum declares no members"]
            );

            return null;
        }

        if (hasDuplicateValues)
        {
            ReportOnce(
                MappingDiagnostics.UnsupportedJsonStringEnum,
                $"dup-val-enum:{TypeDisplay.Identity(enumType)}",
                [
                    _columnDescription,
                    display,
                    "multiple enum members share the same underlying value",
                ]
            );

            return null;
        }

        _allExposedTypesArePublic &= JsonClrTypeInspector.IsPublicType(enumType);

        return new JsonStringEnumShape(
            TypeDisplay.Qualified(enumType),
            EquatableArray.From(members)
        );
    }

    private string ReadEnumMemberWireName(IFieldSymbol field, string enumDisplay)
    {
        var attribute = JsonClrTypeInspector.FindAttribute(
            field,
            JsonClrTypeInspector.SerializationNamespace,
            JsonClrTypeInspector.StringEnumMemberNameAttribute
        );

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
                [
                    _columnDescription,
                    $"{enumDisplay}.{field.Name}",
                    "[JsonStringEnumMemberName] must take a non-null compile-time string constant",
                ]
            );

            return field.Name;
        }

        if (name.IndexOf('\0') >= 0)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"enum-nul:{enumDisplay}.{field.Name}",
                [
                    _columnDescription,
                    $"{enumDisplay}.{field.Name}",
                    "JSON enum member name must not contain a NUL ('\\0') character",
                ]
            );

            return field.Name;
        }

        return name;
    }

    private string ReadWireName(ISymbol member, string memberName, string memberDisplay)
    {
        var attribute = JsonClrTypeInspector.FindAttribute(
            member,
            JsonClrTypeInspector.SerializationNamespace,
            JsonClrTypeInspector.PropertyNameAttribute
        );

        if (attribute is null)
        {
            return JsonNamingPolicyTransform.Apply(memberName, _options.PropertyNamingPolicy);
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
                [
                    _columnDescription,
                    memberDisplay,
                    "[JsonPropertyName] must take a non-null compile-time string constant",
                ]
            );

            return JsonNamingPolicyTransform.Apply(memberName, _options.PropertyNamingPolicy);
        }

        if (name.IndexOf('\0') >= 0)
        {
            ReportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"prop-nul:{memberDisplay}",
                [
                    _columnDescription,
                    memberDisplay,
                    "JSON property name must not contain a NUL ('\\0') character",
                ]
            );

            return JsonNamingPolicyTransform.Apply(memberName, _options.PropertyNamingPolicy);
        }

        return name;
    }

    private JsonIgnoreConditionKind? ReadIgnoreCondition(ISymbol member, string memberDisplay)
    {
        var attribute = JsonClrTypeInspector.FindAttribute(
            member,
            JsonClrTypeInspector.SerializationNamespace,
            JsonClrTypeInspector.IgnoreAttribute
        );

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

            if (
                named.Value.Kind == TypedConstantKind.Error
                || named.Value.Value is not int value
                || !JsonContextOptionsReader.TryReadIgnoreCondition(value, out var condition)
            )
            {
                ReportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"ignore-attr:{memberDisplay}",
                    [
                        _columnDescription,
                        memberDisplay,
                        "[JsonIgnore(Condition = ...)] must be a valid JsonIgnoreCondition (0..5)",
                    ]
                );

                return JsonIgnoreConditionKind.Never;
            }

            return condition;
        }

        return JsonIgnoreConditionKind.Always;
    }

    private void CheckPolymorphic(ITypeSymbol type)
    {
        var isPolymorphic =
            JsonClrTypeInspector.HasAttribute(
                type,
                JsonClrTypeInspector.SerializationNamespace,
                JsonClrTypeInspector.PolymorphicAttribute
            )
            || JsonClrTypeInspector.HasAttribute(
                type,
                JsonClrTypeInspector.SerializationNamespace,
                JsonClrTypeInspector.DerivedTypeAttribute
            );

        if (!isPolymorphic)
        {
            return;
        }

        ReportOnce(
            MappingDiagnostics.DynamicJsonShape,
            $"poly:{TypeDisplay.Identity(type)}",
            [
                _columnDescription,
                $"[JsonPolymorphic] / [JsonDerivedType] on '{TypeDisplay.Readable(type)}'",
            ]
        );
    }

    private void ReportOnce(DiagnosticDescriptor descriptor, string key, string[] arguments)
    {
        if (_reportedDiagnostics.Add(key))
        {
            _report(descriptor, _site, arguments);
        }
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
        var isDocumentPublic = JsonClrTypeInspector.IsPublicType(document);

        if (context is null)
        {
            report(
                MappingDiagnostics.StaticJsonTypeInfoMetadata,
                site,
                [columnDescription, metadataExpression]
            );

            return JsonbSchema.Opaque(isDocumentPublic);
        }

        var reader = new JsonbSchemaReader(
            report,
            site,
            columnDescription,
            columnCriteriaName,
            isDocumentPublic
        );

        return reader.ReadFromContext(document, context);
    }
}
