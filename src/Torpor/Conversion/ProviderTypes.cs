using System;
using System.Collections.Generic;

namespace Torpor.Conversion;

/// <summary>
/// The 18 provider types (ADR-0006, Decision 5): ADR-0004's typed set, plus <see cref="sbyte"/>,
/// <see cref="byte"/>[], <see cref="DateTimeOffset"/>, <see cref="DateOnly"/>,
/// <see cref="TimeOnly"/> and <see cref="TimeSpan"/>. A converter or a component of one of them is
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
    ];

    /// <summary>Gets the provider types, in the order the ADR lists them.</summary>
    public static IReadOnlyList<Type> All => Types;

    /// <summary>Whether <paramref name="type"/> is a provider type.</summary>
    public static bool Contains(Type type) => Array.IndexOf(Types, type) >= 0;
}
