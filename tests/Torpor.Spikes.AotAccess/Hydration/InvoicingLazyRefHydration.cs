using System.Runtime.CompilerServices;
using Torpor.Spikes.Invoicing;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>Option A: private state of the internal lazy struct of <c>Torpor.Spikes.Invoicing</c>.</summary>
internal static class InvoicingLazyRefHydration<T>
    where T : class
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_value")]
    public static extern ref T? Value(ref LazyRef<T> reference);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isLoaded")]
    public static extern ref bool IsLoaded(ref LazyRef<T> reference);
}
