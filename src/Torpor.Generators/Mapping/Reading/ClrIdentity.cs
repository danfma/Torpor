using System.Text;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Names types the way the CLR tells them apart, which the C# display strings do not: nullable
/// reference annotations, tuple element names and <c>dynamic</c> are erased at run time, so
/// <c>Box&lt;string&gt;</c> and <c>Box&lt;string?&gt;</c> are one type there.
/// </summary>
internal static class ClrIdentity
{
    private static readonly SymbolDisplayFormat MetadataFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces
    );

    /// <summary>A key equal for two symbols exactly when they are the same CLR type.</summary>
    public static string KeyOf(ITypeSymbol type)
    {
        var key = new StringBuilder();

        Append(key, type);

        return key.ToString();
    }

    /// <summary>
    /// The metadata name of a non-generic type, with no keyword escapes: <c>Shop.internal.Order</c>,
    /// as <c>Compilation.GetTypeByMetadataName</c> expects it.
    /// </summary>
    public static string MetadataNameOf(INamedTypeSymbol type) =>
        type.ToDisplayString(MetadataFormat);

    private static void Append(StringBuilder key, ITypeSymbol type)
    {
        switch (type)
        {
            case IDynamicTypeSymbol:
                key.Append("object");

                break;

            case IArrayTypeSymbol array:
                Append(key, array.ElementType);
                key.Append('[').Append(',', array.Rank - 1).Append(']');

                break;

            case IPointerTypeSymbol pointer:
                Append(key, pointer.PointedAtType);
                key.Append('*');

                break;

            case INamedTypeSymbol named:
                AppendNamed(key, named.TupleUnderlyingType ?? named);

                break;

            default:
                key.Append(type.ToDisplayString(MetadataFormat));

                break;
        }
    }

    private static void AppendNamed(StringBuilder key, INamedTypeSymbol type)
    {
        if (type.ContainingType is { } outer)
        {
            Append(key, outer);
            key.Append('+').Append(type.MetadataName);
        }
        else
        {
            // The type argument an unbound generic leaves out (List<>) has no namespace.
            if (type.ContainingNamespace is { } container)
            {
                key.Append(container.ToDisplayString()).Append('.');
            }

            key.Append(type.MetadataName);
        }

        if (type.TypeArguments.Length == 0)
        {
            return;
        }

        key.Append('<');

        for (var index = 0; index < type.TypeArguments.Length; index++)
        {
            if (index > 0)
            {
                key.Append(',');
            }

            Append(key, type.TypeArguments[index]);
        }

        key.Append('>');
    }
}
