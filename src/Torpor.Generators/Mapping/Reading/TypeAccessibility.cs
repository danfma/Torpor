using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Whether the generated persistence code, a sibling of the mapping in its namespace and in another
/// file, can name a type. The mapping itself may see more: its own private nested types and the
/// <c>file</c> types of its file.
/// </summary>
internal static class TypeAccessibility
{
    public static bool IsVisibleToGeneratedCode(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => IsVisibleToGeneratedCode(array.ElementType),
            IPointerTypeSymbol pointer => IsVisibleToGeneratedCode(pointer.PointedAtType),
            INamedTypeSymbol named => IsDeclarationVisible(named)
                && named.TypeArguments.All(IsVisibleToGeneratedCode),
            _ => true,
        };

    /// <summary>The type and every type that contains it are neither <c>file</c> nor private or protected.</summary>
    private static bool IsDeclarationVisible(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            var isHidden =
                current.IsFileLocal
                || current.DeclaredAccessibility
                    is Accessibility.Private
                        or Accessibility.Protected
                        or Accessibility.ProtectedAndInternal;

            if (isHidden)
            {
                return false;
            }
        }

        return true;
    }
}
