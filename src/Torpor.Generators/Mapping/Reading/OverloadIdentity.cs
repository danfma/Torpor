using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>The CLR parameter identity used by query and repository member readers alike.</summary>
internal static class OverloadIdentity
{
    public static string ParameterOf(ITypeSymbol type, bool isByReference) =>
        (isByReference ? "&" : "") + ClrIdentity.KeyOf(type);
}
