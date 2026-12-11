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

    private static readonly SymbolDisplayFormat OpenFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithGenericsOptions(
            SymbolDisplayGenericsOptions.None
        );

    /// <summary>A type spelled the same way whoever writes it: nullable annotations left out, so two spellings of one type compare equal.</summary>
    public static string Identity(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    /// <summary>The qualified name of a generic type without its type parameters, <c>global::Shop.Kernel.Reference</c>.</summary>
    public static string Open(INamedTypeSymbol type) => type.ToDisplayString(OpenFormat);

    /// <summary>The name to use in generated code: <c>global::Shop.Order</c>, <c>string?</c>.</summary>
    public static string Qualified(ITypeSymbol type) => type.ToDisplayString(QualifiedFormat);

    /// <summary>The name to use in messages: <c>Shop.Order</c>, <c>string?</c>.</summary>
    public static string Readable(ITypeSymbol type) => type.ToDisplayString(ReadableFormat);
}
