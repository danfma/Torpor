using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>Whether a declaration can be named outside its assembly, ignoring its containers.</summary>
internal static class DeclarationVisibility
{
    public static bool IsVisibleOutside(Accessibility accessibility) =>
        accessibility
            is Accessibility.Public
                or Accessibility.Protected
                or Accessibility.ProtectedOrInternal;
}
