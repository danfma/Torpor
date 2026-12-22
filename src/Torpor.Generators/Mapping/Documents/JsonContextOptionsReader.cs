using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>Exact <c>System.Text.Json.Serialization.JsonIgnoreCondition</c> constants (0..5).</summary>
internal enum JsonIgnoreConditionKind
{
    Never = 0,
    Always = 1,
    WhenWritingDefault = 2,
    WhenWritingNull = 3,
    WhenWriting = 4,
    WhenReading = 5,
}

/// <summary>
/// Transient serializer options read from <c>[JsonSourceGenerationOptions]</c> for one schema read
/// pass. Never stored in <see cref="JsonbSchema"/> or <see cref="EntityMap"/>.
/// </summary>
internal sealed record JsonContextOptions(
    JsonKnownNamingPolicyKind PropertyNamingPolicy,
    JsonIgnoreConditionKind DefaultIgnoreCondition,
    bool IncludeFields,
    bool IgnoreReadOnlyProperties,
    bool IgnoreReadOnlyFields,
    bool UseStringEnumConverter,
    bool StopsRootInference,
    HashSet<ITypeSymbol> CustomConverterTargets,
    HashSet<ITypeSymbol> StringEnumConverterTargets
)
{
    public static JsonContextOptions Default() =>
        new(
            JsonKnownNamingPolicyKind.Unspecified,
            JsonIgnoreConditionKind.Never,
            IncludeFields: false,
            IgnoreReadOnlyProperties: false,
            IgnoreReadOnlyFields: false,
            UseStringEnumConverter: false,
            StopsRootInference: false,
            new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
            new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)
        );
}

/// <summary>
/// Reads <c>[JsonSourceGenerationOptions]</c> on a <c>JsonSerializerContext</c> without invoking
/// <c>System.Text.Json</c> (ADR-0037, Decision 1).
/// </summary>
internal static class JsonContextOptionsReader
{
    // Exact System.Text.Json.JsonSerializerDefaults values (General = 0, Web = 1, Strict = 2 on .NET 11).
    private const int DefaultsGeneral = 0;
    private const int DefaultsWeb = 1;
    private const int DefaultsStrict = 2;

    // Exact System.Text.Json.Serialization.JsonKnownReferenceHandler.Preserve value.
    private const int ReferenceHandlerPreserve = 1;

    /// <summary>Validates that <paramref name="value"/> is a defined <c>JsonIgnoreCondition</c> (0..5).</summary>
    public static bool TryReadIgnoreCondition(int value, out JsonIgnoreConditionKind condition)
    {
        if (value is >= 0 and <= 5)
        {
            condition = (JsonIgnoreConditionKind)value;
            return true;
        }

        condition = JsonIgnoreConditionKind.Never;
        return false;
    }

    /// <summary>Reads context options from <paramref name="context"/>.</summary>
    public static JsonContextOptions Read(
        INamedTypeSymbol context,
        string columnDescription,
        Action<DiagnosticDescriptor, string, string[]> reportOnce
    )
    {
        var attribute = JsonClrTypeInspector.FindAttribute(
            context,
            JsonClrTypeInspector.SerializationNamespace,
            JsonClrTypeInspector.OptionsAttribute
        );

        if (attribute is null)
        {
            return JsonContextOptions.Default();
        }

        var state = new OptionsAccumulator(
            TypeDisplay.Readable(context),
            columnDescription,
            reportOnce
        );

        state.ApplyConstructorDefaults(attribute);
        state.ApplyNamedArguments(attribute);

        return state.Build();
    }

    private sealed class OptionsAccumulator(
        string contextName,
        string columnDescription,
        Action<DiagnosticDescriptor, string, string[]> reportOnce
    )
    {
        private readonly HashSet<ITypeSymbol> _customConverterTargets = new(
            SymbolEqualityComparer.Default
        );
        private readonly HashSet<ITypeSymbol> _stringEnumConverterTargets = new(
            SymbolEqualityComparer.Default
        );

        private JsonKnownNamingPolicyKind _propertyNamingPolicy =
            JsonKnownNamingPolicyKind.Unspecified;
        private JsonIgnoreConditionKind _defaultIgnoreCondition = JsonIgnoreConditionKind.Never;
        private bool _includeFields;
        private bool _ignoreReadOnlyProperties;
        private bool _ignoreReadOnlyFields;
        private bool _useStringEnumConverter;
        private bool _stopsRootInference;

        public void ApplyConstructorDefaults(AttributeData attribute)
        {
            if (attribute.ConstructorArguments.Length == 0)
            {
                return;
            }

            var arg = attribute.ConstructorArguments[0];

            if (arg.Kind == TypedConstantKind.Error || arg.Value is not int defaults)
            {
                reportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"opt-defaults:{contextName}",
                    [
                        columnDescription,
                        contextName,
                        "JsonSerializerDefaults constructor argument is not a readable compile-time constant",
                    ]
                );

                return;
            }

            switch (defaults)
            {
                case DefaultsGeneral:
                case DefaultsStrict:
                    _propertyNamingPolicy = JsonKnownNamingPolicyKind.Unspecified;
                    break;

                case DefaultsWeb:
                    _propertyNamingPolicy = JsonKnownNamingPolicyKind.CamelCase;
                    break;

                default:
                    reportOnce(
                        MappingDiagnostics.InvalidJsonAttributeArgument,
                        $"opt-defaults:{contextName}",
                        [
                            columnDescription,
                            contextName,
                            $"JsonSerializerDefaults value '{defaults}' is not supported",
                        ]
                    );
                    break;
            }
        }

        public void ApplyNamedArguments(AttributeData attribute)
        {
            foreach (var named in attribute.NamedArguments)
            {
                var constant = named.Value;

                if (constant.Kind == TypedConstantKind.Error)
                {
                    reportOnce(
                        MappingDiagnostics.InvalidJsonAttributeArgument,
                        $"opt-err:{contextName}:{named.Key}",
                        [
                            columnDescription,
                            contextName,
                            $"'{named.Key}' is not a readable compile-time constant",
                        ]
                    );

                    continue;
                }

                switch (named.Key)
                {
                    case "PropertyNamingPolicy":
                        ApplyPropertyNamingPolicy(constant);
                        break;

                    case "DictionaryKeyPolicy":
                        ValidateDictionaryKeyPolicy(constant);
                        break;

                    case "DefaultIgnoreCondition":
                        ApplyDefaultIgnoreCondition(constant);
                        break;

                    case "IncludeFields":
                        if (constant.Value is bool include)
                        {
                            _includeFields = include;
                        }

                        break;

                    case "IgnoreReadOnlyProperties":
                        if (constant.Value is bool ignoreReadOnlyProperties)
                        {
                            _ignoreReadOnlyProperties = ignoreReadOnlyProperties;
                        }

                        break;

                    case "IgnoreReadOnlyFields":
                        if (constant.Value is bool ignoreReadOnlyFields)
                        {
                            _ignoreReadOnlyFields = ignoreReadOnlyFields;
                        }

                        break;

                    case "UseStringEnumConverter":
                        if (constant.Value is bool useStringEnum)
                        {
                            _useStringEnumConverter = useStringEnum;
                        }

                        break;

                    case "ReferenceHandler":
                        if (
                            constant.Value is int refHandler
                            && refHandler == ReferenceHandlerPreserve
                        )
                        {
                            _stopsRootInference = true;

                            reportOnce(
                                MappingDiagnostics.UninferableJsonConverter,
                                $"ref-preserve:{contextName}",
                                [
                                    columnDescription,
                                    "ReferenceHandler.Preserve wraps objects and arrays in $id/$ref/$values envelopes",
                                ]
                            );
                        }

                        break;

                    case "Converters":
                        if (constant.Kind == TypedConstantKind.Array && !constant.IsNull)
                        {
                            foreach (var element in constant.Values)
                            {
                                ApplyContextConverter(element);
                            }
                        }

                        break;
                }
            }
        }

        public JsonContextOptions Build() =>
            new(
                _propertyNamingPolicy,
                _defaultIgnoreCondition,
                _includeFields,
                _ignoreReadOnlyProperties,
                _ignoreReadOnlyFields,
                _useStringEnumConverter,
                _stopsRootInference,
                _customConverterTargets,
                _stringEnumConverterTargets
            );

        private void ApplyPropertyNamingPolicy(TypedConstant constant)
        {
            if (
                constant.Value is int naming
                && JsonNamingPolicyTransform.TryFromInt(naming, out var parsed)
            )
            {
                if (parsed != JsonKnownNamingPolicyKind.Unspecified)
                {
                    _propertyNamingPolicy = parsed;
                }

                return;
            }

            reportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"opt-naming:{contextName}",
                [
                    columnDescription,
                    contextName,
                    $"PropertyNamingPolicy value '{constant.Value}' is not a supported JsonKnownNamingPolicy (0..5)",
                ]
            );
        }

        private void ValidateDictionaryKeyPolicy(TypedConstant constant)
        {
            if (
                constant.Value is int dictNaming
                && JsonNamingPolicyTransform.TryFromInt(dictNaming, out _)
            )
            {
                return;
            }

            reportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"opt-dict-naming:{contextName}",
                [
                    columnDescription,
                    contextName,
                    $"DictionaryKeyPolicy value '{constant.Value}' is not a supported JsonKnownNamingPolicy (0..5)",
                ]
            );
        }

        private void ApplyDefaultIgnoreCondition(TypedConstant constant)
        {
            if (
                constant.Value is int ignoreCondition
                && TryReadIgnoreCondition(ignoreCondition, out var parsed)
            )
            {
                _defaultIgnoreCondition = parsed;
                return;
            }

            reportOnce(
                MappingDiagnostics.InvalidJsonAttributeArgument,
                $"opt-ignore:{contextName}",
                [
                    columnDescription,
                    contextName,
                    $"DefaultIgnoreCondition value '{constant.Value}' is not a valid JsonIgnoreCondition (0..5)",
                ]
            );
        }

        private void ApplyContextConverter(TypedConstant element)
        {
            if (
                element.Kind == TypedConstantKind.Error
                || element.Value is not ITypeSymbol converter
                || converter.TypeKind == TypeKind.Error
            )
            {
                reportOnce(
                    MappingDiagnostics.InvalidJsonAttributeArgument,
                    $"opt-conv:{contextName}",
                    [columnDescription, contextName, "Converters contains an unreadable type entry"]
                );

                return;
            }

            if (JsonClrTypeInspector.IsExactJsonStringEnumConverter(converter, out var targetEnum))
            {
                if (targetEnum is null)
                {
                    _useStringEnumConverter = true;
                }
                else
                {
                    _stringEnumConverterTargets.Add(
                        JsonClrTypeInspector.UnwrapNullable(targetEnum)
                    );
                }

                return;
            }

            if (JsonClrTypeInspector.IsSubtypeOfJsonStringEnumConverter(converter))
            {
                _stopsRootInference = true;

                reportOnce(
                    MappingDiagnostics.UnsupportedJsonStringEnum,
                    $"conv-enum-sub:{TypeDisplay.Identity(converter)}",
                    [
                        columnDescription,
                        TypeDisplay.Readable(converter),
                        "custom JsonStringEnumConverter subclasses cannot be evaluated statically",
                    ]
                );

                return;
            }

            if (JsonClrTypeInspector.TryGetGenericConverterTarget(converter, out var target))
            {
                _customConverterTargets.Add(JsonClrTypeInspector.UnwrapNullable(target));
                return;
            }

            if (
                JsonClrTypeInspector.InheritsFrom(
                    converter,
                    JsonClrTypeInspector.SerializationNamespace,
                    JsonClrTypeInspector.ConverterFactoryBaseType
                )
            )
            {
                _stopsRootInference = true;

                reportOnce(
                    MappingDiagnostics.UninferableJsonConverter,
                    $"factory:{TypeDisplay.Identity(converter)}",
                    [
                        columnDescription,
                        $"context converter factory '{TypeDisplay.Readable(converter)}' can match arbitrary types at runtime",
                    ]
                );
            }
        }
    }
}
