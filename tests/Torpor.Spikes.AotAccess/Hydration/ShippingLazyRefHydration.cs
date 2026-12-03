using System;
using System.Runtime.CompilerServices;
using Torpor.Spikes.Shipping.LazyLoading;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>Option B: private state of the lazy struct generated into <c>Torpor.Spikes.Shipping</c>.</summary>
internal static class ShippingLazyRefHydration<T, TId>
    where T : class
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_value")]
    public static extern ref T? Value(ref LazyRef<T, TId> reference);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
    public static extern ref TId Id(ref LazyRef<T, TId> reference);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_loader")]
    public static extern ref Func<TId, T>? Loader(ref LazyRef<T, TId> reference);
}
