using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>How the reader turns type symbols into the strings the pipeline model carries.</summary>
internal static class TypeDisplay
{
    private static readonly SymbolDisplayFormat QualifiedFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    private static readonly SymbolDisplayFormat ReadableFormat =
        QualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

    /// <summary>The name to use in generated code: <c>global::Shop.Order</c>, <c>string?</c>.</summary>
    public static string Qualified(ITypeSymbol type) => type.ToDisplayString(QualifiedFormat);

    /// <summary>The name to use in messages: <c>Shop.Order</c>, <c>string?</c>.</summary>
    public static string Readable(ITypeSymbol type) => type.ToDisplayString(ReadableFormat);
}
