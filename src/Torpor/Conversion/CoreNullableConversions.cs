using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Conversion;

/// <summary>
/// The core's nullable set (ADR-0006, Decision 4): one entry for each of these 17
/// <see cref="Nullable{T}"/> types and no other, in every session factory. The core owns this list
/// and depends on no adapter's table. A value object's nullable comes from its own registration.
/// </summary>
/// <remarks>
/// Every underlying type is a provider type (<see cref="ProviderTypes"/>), which no registration
/// may claim, so a mapping can neither replace nor make ambiguous one of these entries. The
/// entries are stateless and shared by every registry.
/// </remarks>
internal static class CoreNullableConversions
{
    private static readonly ValueConversion[] Entries =
    [
        new NullableProviderConversion<bool>(),
        new NullableProviderConversion<byte>(),
        new NullableProviderConversion<short>(),
        new NullableProviderConversion<int>(),
        new NullableProviderConversion<long>(),
        new NullableProviderConversion<float>(),
        new NullableProviderConversion<double>(),
        new NullableProviderConversion<decimal>(),
        new NullableProviderConversion<char>(),
        new NullableProviderConversion<Guid>(),
        new NullableProviderConversion<DateTime>(),
        new NullableProviderConversion<sbyte>(),
        new NullableProviderConversion<DateTimeOffset>(),
        new NullableProviderConversion<DateOnly>(),
        new NullableProviderConversion<TimeOnly>(),
        new NullableProviderConversion<TimeSpan>(),
        new NullableProviderConversion<uint>(),
    ];

    /// <summary>Gets the entries, one per type of the set.</summary>
    public static IReadOnlyList<ValueConversion> All => Entries;

    /// <summary>Gets the types of the set.</summary>
    public static IEnumerable<Type> Types => Entries.Select(entry => entry.Type);
}
