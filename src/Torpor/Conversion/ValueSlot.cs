using System.Threading;

namespace Torpor.Conversion;

/// <summary>
/// Gives each type a process-wide index into the entries of <see cref="ValueConversions"/>,
/// assigned on first use, so a parameter or a column finds its conversion by indexing an array
/// instead of hashing a <see cref="System.Type"/>. Unconstrained, unlike the entity slot: a
/// <see cref="System.Nullable{T}"/>, a reference type and a value type each get their own index.
/// </summary>
/// <remarks>
/// Indices are process-global and never reused. A registry sizes its array to the highest index it
/// holds, so a type no registry knows costs only the bounds check that misses it.
/// </remarks>
internal static class ValueSlot<T>
{
    public static readonly int Index = ValueSlotCounter.Next();
}

internal static class ValueSlotCounter
{
    private static int _next = -1;

    public static int Next() => Interlocked.Increment(ref _next);
}
