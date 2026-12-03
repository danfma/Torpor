using System.Runtime.CompilerServices;
using Torpor.Spikes.Invoicing;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>Option A: the lazy struct is internal, but visible here through InternalsVisibleTo.</summary>
internal static class InvoiceHydration
{
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern Invoice Create();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_payer")]
    public static extern ref LazyRef<Payer> Payer(Invoice invoice);
}
