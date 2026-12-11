using System;
using System.Collections.Generic;

namespace Torpor.Conversion;

/// <summary>
/// The 19 provider types (ADR-0006, Decision 5): ADR-0004's typed set, plus <see cref="sbyte"/>,
/// <see cref="byte"/>[], <see cref="DateTimeOffset"/>, <see cref="DateOnly"/>,
/// <see cref="TimeOnly"/> and <see cref="TimeSpan"/>, and <see cref="uint"/> (ADR-0030, Decision 1). A converter or a component of one of them is
/// never registered for a whole session factory: it applies to its mapped column only.
/// </summary>
/// <remarks>
/// The mapping generator keeps a copy of this list, because it cannot reference the core; a
/// generator test asserts that the copy equals this one.
/// </remarks>
internal static class ProviderTypes
{
    private static readonly Type[] Types =
    [
        typeof(bool),
        typeof(byte),
        typeof(short),
        typeof(int),
        typeof(long),
        typeof(float),
        typeof(double),
        typeof(decimal),
        typeof(char),
        typeof(string),
        typeof(Guid),
        typeof(DateTime),
        typeof(sbyte),
        typeof(byte[]),
        typeof(DateTimeOffset),
        typeof(DateOnly),
        typeof(TimeOnly),
        typeof(TimeSpan),
        typeof(uint),
    ];

    // IEnumerable<T> of each provider type and of the nullable of each value provider type (the
    // driver binds int?[] as an array too), written out so the check needs no MakeGenericType
    // (Native AOT) and no GetInterfaces (trimming). A test keeps it in step with Types.
    private static readonly Type[] Collections =
    [
        typeof(IEnumerable<bool>),
        typeof(IEnumerable<byte>),
        typeof(IEnumerable<short>),
        typeof(IEnumerable<int>),
        typeof(IEnumerable<long>),
        typeof(IEnumerable<float>),
        typeof(IEnumerable<double>),
        typeof(IEnumerable<decimal>),
        typeof(IEnumerable<char>),
        typeof(IEnumerable<string>),
        typeof(IEnumerable<Guid>),
        typeof(IEnumerable<DateTime>),
        typeof(IEnumerable<sbyte>),
        typeof(IEnumerable<byte[]>),
        typeof(IEnumerable<DateTimeOffset>),
        typeof(IEnumerable<DateOnly>),
        typeof(IEnumerable<TimeOnly>),
        typeof(IEnumerable<TimeSpan>),
        typeof(IEnumerable<uint>),
        typeof(IEnumerable<bool?>),
        typeof(IEnumerable<byte?>),
        typeof(IEnumerable<short?>),
        typeof(IEnumerable<int?>),
        typeof(IEnumerable<long?>),
        typeof(IEnumerable<float?>),
        typeof(IEnumerable<double?>),
        typeof(IEnumerable<decimal?>),
        typeof(IEnumerable<char?>),
        typeof(IEnumerable<Guid?>),
        typeof(IEnumerable<DateTime?>),
        typeof(IEnumerable<sbyte?>),
        typeof(IEnumerable<DateTimeOffset?>),
        typeof(IEnumerable<DateOnly?>),
        typeof(IEnumerable<TimeOnly?>),
        typeof(IEnumerable<TimeSpan?>),
        typeof(IEnumerable<uint?>),
    ];

    /// <summary>Gets the provider types, in the order the ADR lists them.</summary>
    public static IReadOnlyList<Type> All => Types;

    /// <summary>Whether <paramref name="type"/> is a provider type.</summary>
    public static bool Contains(Type type) => Array.IndexOf(Types, type) >= 0;

    /// <summary>
    /// Whether <paramref name="type"/> is a collection of a provider type or of its nullable, which
    /// the driver may bind as an array: an array of one, or a type that implements
    /// <see cref="IEnumerable{T}"/> of one. Which of those the driver accepts is the adapter's: Npgsql
    /// takes arrays and lists, and the Npgsql binder types only those of a <see cref="uint"/> as
    /// <c>xid[]</c>.
    /// </summary>
    public static bool ContainsElementsOf(Type type) =>
        Array.Exists(Collections, collection => collection.IsAssignableFrom(type));
}
