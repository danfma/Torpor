using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>Which typed <c>DbDataReader</c> getter, if any, reads a provider type (ADR-0004, Decision 2).</summary>
internal static class TypedGetters
{
    public static TypedGetter Of(ITypeSymbol type) =>
        type.SpecialType switch
        {
            SpecialType.System_Boolean => TypedGetter.Boolean,
            SpecialType.System_Byte => TypedGetter.Byte,
            SpecialType.System_Int16 => TypedGetter.Int16,
            SpecialType.System_Int32 => TypedGetter.Int32,
            SpecialType.System_Int64 => TypedGetter.Int64,
            SpecialType.System_Single => TypedGetter.Float,
            SpecialType.System_Double => TypedGetter.Double,
            SpecialType.System_Decimal => TypedGetter.Decimal,
            SpecialType.System_Char => TypedGetter.Char,
            SpecialType.System_String => TypedGetter.String,
            SpecialType.System_DateTime => TypedGetter.DateTime,
            _ => IsGuid(type) ? TypedGetter.Guid : TypedGetter.None,
        };

    /// <summary>The <c>DbDataReader</c> method of a typed getter, or null when the type has none.</summary>
    public static string? MethodName(TypedGetter getter) =>
        getter switch
        {
            TypedGetter.Boolean => "GetBoolean",
            TypedGetter.Byte => "GetByte",
            TypedGetter.Int16 => "GetInt16",
            TypedGetter.Int32 => "GetInt32",
            TypedGetter.Int64 => "GetInt64",
            TypedGetter.Float => "GetFloat",
            TypedGetter.Double => "GetDouble",
            TypedGetter.Decimal => "GetDecimal",
            TypedGetter.Char => "GetChar",
            TypedGetter.String => "GetString",
            TypedGetter.Guid => "GetGuid",
            TypedGetter.DateTime => "GetDateTime",
            _ => null,
        };

    private static bool IsGuid(ITypeSymbol type) =>
        type
            is INamedTypeSymbol
            {
                Name: "Guid",
                Arity: 0,
                ContainingNamespace:
                { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
            };
}
