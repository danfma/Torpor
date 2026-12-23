using System.Collections.Generic;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The array and list entries that follow from one element entry, so a collection of a registered
/// type binds through the registration of the type.
/// </summary>
internal static class CollectionConversions
{
    /// <summary>
    /// The entries for elements converted to <typeparamref name="TProvider"/>, or none for a
    /// <see cref="byte"/> or <see cref="sbyte"/> provider: the driver writes <c>byte[]</c> as
    /// <c>bytea</c>, not as an array.
    /// </summary>
    public static IReadOnlyList<ValueConversion> Of<TElement, TProvider>(
        ElementArray<TElement> array,
        string registration
    ) =>
        typeof(TProvider) == typeof(byte) || typeof(TProvider) == typeof(sbyte)
            ? []
            :
            [
                new ArrayConversion<TElement>(array, registration),
                new ListConversion<TElement>(array, registration),
            ];

    /// <summary>The entries that refuse a collection of a native database enum, naming it.</summary>
    public static IReadOnlyList<ValueConversion> Unsupported<TElement>(
        string registration,
        string databaseType
    ) =>
        [
            new UnsupportedNativeEnumCollectionConversion<TElement[], TElement>(
                registration,
                databaseType
            ),
            new UnsupportedNativeEnumCollectionConversion<List<TElement>, TElement>(
                registration,
                databaseType
            ),
        ];
}
