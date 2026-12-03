using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// How a field's type is read from its column: the field type as generated code names it, the type
/// the data reader returns (the underlying type of <c>T?</c>), the typed getter that reads it and
/// what a NULL column becomes.
/// </summary>
/// <remarks>
/// A reference type's nullability is an annotation, invisible at run time, so it is taken from the
/// mapping: <c>string?</c> reads NULL as null, <c>string</c> rejects NULL with a descriptive
/// exception, and a nullable-oblivious <c>string</c> (<c>#nullable disable</c>) reads NULL as null
/// and is generated as <c>string?</c>, so the generated code stays warning-free.
/// </remarks>
internal readonly record struct ColumnValueType(
    string FieldType,
    string ReadType,
    TypedGetter ReadGetter,
    NullHandling NullHandling
)
{
    public static ColumnValueType Of(ITypeSymbol fieldType)
    {
        if (NullableValueUnderlying(fieldType) is { } underlying)
        {
            return new ColumnValueType(
                TypeDisplay.Qualified(fieldType),
                TypeDisplay.Qualified(underlying),
                TypedGetters.Of(underlying),
                NullHandling.ReadAsNull
            );
        }

        if (!fieldType.IsReferenceType)
        {
            var qualified = TypeDisplay.Qualified(fieldType);

            return new ColumnValueType(
                qualified,
                qualified,
                TypedGetters.Of(fieldType),
                NullHandling.None
            );
        }

        var readType = TypeDisplay.Qualified(
            fieldType.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
        );

        var getter = TypedGetters.Of(fieldType);

        return fieldType.NullableAnnotation == NullableAnnotation.NotAnnotated
            ? new ColumnValueType(readType, readType, getter, NullHandling.Reject)
            : new ColumnValueType(
                TypeDisplay.Qualified(
                    fieldType.WithNullableAnnotation(NullableAnnotation.Annotated)
                ),
                readType,
                getter,
                NullHandling.ReadAsNull
            );
    }

    /// <summary><c>int?</c> → <c>int</c>; null for any other type.</summary>
    private static ITypeSymbol? NullableValueUnderlying(ITypeSymbol type)
    {
        var isNullableValue = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

        return isNullableValue ? ((INamedTypeSymbol)type).TypeArguments[0] : null;
    }
}
