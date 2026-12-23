using System.Collections.Generic;
using Torpor.Sql;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The array and list entries that follow from one element entry, so a collection of a registered
/// type binds through the registration of the type, or is refused with the reason.
/// </summary>
internal static class CollectionConversions
{
    /// <summary>The entries for elements that are never NULL.</summary>
    public static IReadOnlyList<ValueConversion> Of<TElement, TProvider>(
        ElementArray<TElement> array,
        string registration
    )
        where TProvider : notnull
    {
        // byte[] is itself a provider type, bound as one binary value: it cannot stand for an array.
        if (typeof(TProvider) == typeof(byte) || typeof(TProvider) == typeof(sbyte))
        {
            return Refused<TElement>(
                registration,
                $"it converts to {TypeNames.Of<TProvider>()}, and an array of that is a binary value, not an array"
            );
        }

        return
        [
            new ArrayConversion<TElement>(array, registration),
            new ListConversion<TElement>(array, registration),
        ];
    }

    /// <summary>The entries for elements that can be NULL.</summary>
    public static IReadOnlyList<ValueConversion> OfNullable<TElement, TProvider>(
        ElementArray<TElement> array,
        string registration
    )
        where TProvider : notnull =>
        NullableProviderArray.Supports<TProvider>()
            ? Of<TElement, TProvider>(array, registration)
            : Refused<TElement>(
                registration,
                $"it converts to {TypeNames.Of<TProvider>()}, of which Torpor has no array with NULL elements"
            );

    /// <summary>The entries that refuse a collection of a native database enum.</summary>
    public static IReadOnlyList<ValueConversion> NativeEnum<TElement>(
        string registration,
        string databaseType
    ) =>
        Refused<TElement>(
            registration,
            $"it is stored as the native database enum {databaseType}, whose array type cannot be named yet"
        );

    private static IReadOnlyList<ValueConversion> Refused<TElement>(
        string registration,
        string cause
    )
    {
        var reason =
            $"Binding an array or list of '{TypeNames.Of<TElement>()}' is not supported yet: {cause}. "
            + "Write one hole per value.";

        return
        [
            new UnboundCollectionConversion<TElement[]>(registration, reason),
            new UnboundCollectionConversion<List<TElement>>(registration, reason),
        ];
    }
}
