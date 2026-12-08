using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>How the readers of a context turn symbols into the names messages show.</summary>
internal static class DisplayFormats
{
    /// <summary>A type as it is usually written: no namespace, with its nullable annotation (<c>ValueTask&lt;Order?&gt;</c>).</summary>
    public static readonly SymbolDisplayFormat Short =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );
}
