using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The 19 provider types of ADR-0006, Decision 5 (with ADR-0030's <c>uint</c>), by CLR full name: a converter whose domain type is
/// one of them applies to its mapped column only, so <c>AddTo</c> never registers it. A copy of the
/// core's <c>Torpor.Conversion.ProviderTypes</c>, which this netstandard2.0 generator cannot
/// reference; a generator test asserts that both lists are equal.
/// </summary>
internal static class ProviderTypes
{
    private static readonly SymbolDisplayFormat FullNameFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
    );

    private static readonly string[] Names =
    [
        "System.Boolean",
        "System.Byte",
        "System.Int16",
        "System.Int32",
        "System.Int64",
        "System.Single",
        "System.Double",
        "System.Decimal",
        "System.Char",
        "System.String",
        "System.Guid",
        "System.DateTime",
        "System.SByte",
        "System.Byte[]",
        "System.DateTimeOffset",
        "System.DateOnly",
        "System.TimeOnly",
        "System.TimeSpan",
        "System.UInt32",
    ];

    /// <summary>Gets the CLR full names of the provider types, in the order the ADR lists them.</summary>
    public static IReadOnlyList<string> FullNames => Names;

    /// <summary>Whether <paramref name="type"/> is a provider type; its nullability is ignored.</summary>
    public static bool Contains(ITypeSymbol type) =>
        Names.Contains(type.ToDisplayString(FullNameFormat));
}
