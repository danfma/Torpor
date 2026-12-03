using System.Runtime.CompilerServices;
using Torpor.Spikes.Ordering;

namespace Torpor.Spikes.AotAccess.Hydration;

internal static class MoneyHydration
{
    /// <summary>Private value-object constructor: rebuilds persisted state without re-validating.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern Money Create(decimal amount, string currency);
}
