using System;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// An array of a provider type that can hold NULL elements: <c>TProvider?[]</c> for a value type,
/// <c>TProvider[]</c> with null entries for a reference type. Every element starts as NULL.
/// </summary>
internal abstract class NullableProviderArray<TProvider>
    where TProvider : notnull
{
    /// <summary>Stores a value at <paramref name="index"/>.</summary>
    /// <param name="index">The position.</param>
    /// <param name="value">The value.</param>
    public abstract void Set(int index, TProvider value);

    /// <summary>Binds the array as one parameter.</summary>
    /// <param name="sink">The parameters receiving it.</param>
    public abstract void AddTo(ParameterSink sink);
}

/// <summary>
/// Creates a <see cref="NullableProviderArray{TProvider}"/>. A <see cref="Nullable{T}"/> of a generic
/// provider type cannot be written without <c>MakeGenericType</c>, which Native AOT does not have, so
/// each value provider type the driver takes in an array is written out. A provider value type outside
/// this list has no array of NULL-able elements.
/// </summary>
internal static class NullableProviderArray
{
    /// <summary>Whether <see cref="Of{TProvider}"/> can create an array of this provider type.</summary>
    public static bool Supports<TProvider>()
        where TProvider : notnull =>
        !typeof(TProvider).IsValueType || Values<TProvider>(0) is not null;

    /// <summary>Creates an array of <paramref name="length"/> NULL elements.</summary>
    /// <exception cref="NotSupportedException">The provider type is not supported.</exception>
    public static NullableProviderArray<TProvider> Of<TProvider>(int length)
        where TProvider : notnull
    {
        if (!typeof(TProvider).IsValueType)
        {
            return new NullableReferenceArray<TProvider>(length);
        }

        return Values<TProvider>(length)
            ?? throw new NotSupportedException(
                $"'{TypeNames.Of<TProvider>()}' has no array of nullable elements."
            );
    }

    // Each test is constant per instantiation. byte and sbyte are absent: see CollectionConversions.
    private static NullableProviderArray<TProvider>? Values<TProvider>(int length)
        where TProvider : notnull =>
        typeof(TProvider) == typeof(Guid) ? As<TProvider, Guid>(length)
        : typeof(TProvider) == typeof(int) ? As<TProvider, int>(length)
        : typeof(TProvider) == typeof(long) ? As<TProvider, long>(length)
        : typeof(TProvider) == typeof(short) ? As<TProvider, short>(length)
        : typeof(TProvider) == typeof(bool) ? As<TProvider, bool>(length)
        : typeof(TProvider) == typeof(float) ? As<TProvider, float>(length)
        : typeof(TProvider) == typeof(double) ? As<TProvider, double>(length)
        : typeof(TProvider) == typeof(decimal) ? As<TProvider, decimal>(length)
        : typeof(TProvider) == typeof(char) ? As<TProvider, char>(length)
        : typeof(TProvider) == typeof(DateTime) ? As<TProvider, DateTime>(length)
        : typeof(TProvider) == typeof(DateTimeOffset) ? As<TProvider, DateTimeOffset>(length)
        : typeof(TProvider) == typeof(DateOnly) ? As<TProvider, DateOnly>(length)
        : typeof(TProvider) == typeof(TimeOnly) ? As<TProvider, TimeOnly>(length)
        : typeof(TProvider) == typeof(TimeSpan) ? As<TProvider, TimeSpan>(length)
        : typeof(TProvider) == typeof(uint) ? As<TProvider, uint>(length)
        : null;

    // Only reached when TValue is TProvider, so the cast of the array object cannot fail.
    private static NullableProviderArray<TProvider> As<TProvider, TValue>(int length)
        where TProvider : notnull
        where TValue : struct =>
        (NullableProviderArray<TProvider>)(object)new NullableValueArray<TValue>(length);
}
