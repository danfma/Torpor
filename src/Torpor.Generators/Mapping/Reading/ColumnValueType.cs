using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// How a field's type is read from its column: the field type itself, the type the data reader
/// returns (the underlying type of <c>T?</c>) and whether the column may be NULL.
/// </summary>
internal readonly record struct ColumnValueType(string FieldType, string ReadType, bool IsNullable)
{
    public static ColumnValueType Of(ITypeSymbol fieldType)
    {
        var underlying = NullableValueUnderlying(fieldType);

        var readType = underlying
            ?? fieldType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        var isNullable =
            underlying is not null
            || (
                fieldType.IsReferenceType
                && fieldType.NullableAnnotation == NullableAnnotation.Annotated
            );

        return new ColumnValueType(
            TypeDisplay.Qualified(fieldType),
            TypeDisplay.Qualified(readType),
            isNullable
        );
    }

    /// <summary><c>int?</c> → <c>int</c>; null for any other type.</summary>
    private static ITypeSymbol? NullableValueUnderlying(ITypeSymbol type)
    {
        var isNullableValue = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

        return isNullableValue ? ((INamedTypeSymbol)type).TypeArguments[0] : null;
    }
}
