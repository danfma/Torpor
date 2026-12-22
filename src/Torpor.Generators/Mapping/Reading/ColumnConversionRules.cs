using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Pure column conversion and symbol-classification rules shared by <see cref="MappingReader"/>
/// and <see cref="ElementBagReader"/> so both readers enforce identical nullability, converter,
/// visibility, and catalog-registration semantics.
/// </summary>
internal static class ColumnConversionRules
{
    /// <summary>Whether <paramref name="type"/> is <c>Nullable&lt;T&gt;</c>.</summary>
    public static bool IsNullableValue(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    /// <summary>
    /// The type without its nullability when it is nullable (<c>T?</c> value type, or a reference
    /// type annotated <c>?</c>); null otherwise, oblivious types included.
    /// </summary>
    public static ITypeSymbol? NonNullableDomainOf(ITypeSymbol type) =>
        type switch
        {
            INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable => nullable.TypeArguments[0],
            { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } =>
                type.WithNullableAnnotation(NullableAnnotation.NotAnnotated),
            _ => null,
        };

    /// <summary>
    /// The domain type declared by <paramref name="converter"/>'s
    /// <c>IValueConverter&lt;TDomain, TProvider&gt;</c> interface matching both
    /// <paramref name="fieldType"/> and <paramref name="provider"/>, or null when none matches.
    /// </summary>
    public static ITypeSymbol? DeclaredDomain(
        ITypeSymbol converter,
        ITypeSymbol provider,
        ITypeSymbol fieldType
    ) =>
        converter
            .AllInterfaces.FirstOrDefault(@interface =>
                TorporNames.IsValueConverter(@interface)
                && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], fieldType)
                && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[1], provider)
            )
            ?.TypeArguments[0];

    /// <summary>
    /// How <c>AddTo</c> registers a converter's domain type: never a provider type, and never a
    /// <c>Nullable&lt;X&gt;</c>, which the catalog cannot register.
    /// </summary>
    public static DomainRegistration RegistrationOf(ITypeSymbol domain) =>
        ProviderTypes.Contains(domain) || IsNullableValue(domain) ? DomainRegistration.None
        : domain.IsValueType ? DomainRegistration.Struct
        : DomainRegistration.Class;

    /// <summary>The typed <c>DbDataReader</c> getter for an enum storage provider type.</summary>
    public static TypedGetter EnumGetter(string provider) =>
        provider switch
        {
            "short" => TypedGetter.Int16,
            "int" => TypedGetter.Int32,
            "long" => TypedGetter.Int64,
            _ => TypedGetter.String,
        };

    /// <summary>Whether <paramref name="type"/> and all its containing/argument types are public.</summary>
    public static bool IsPublicType(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => IsPublicType(array.ElementType),
            INamedTypeSymbol named => named.DeclaredAccessibility == Accessibility.Public
                && (named.ContainingType is null || IsPublicType(named.ContainingType))
                && named.TypeArguments.All(IsPublicType),
            _ => false,
        };

    /// <summary>The underlying type read for <paramref name="type"/> (<c>T?</c> → <c>T</c>).</summary>
    public static ITypeSymbol ReadValueType(ITypeSymbol type) =>
        type
            is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable
            ? nullable.TypeArguments[0]
            : type;
}
