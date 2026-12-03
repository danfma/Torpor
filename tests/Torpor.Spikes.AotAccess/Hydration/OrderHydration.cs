using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Torpor.Spikes.Ordering;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>Hand-written stand-in for what the Torpor generator will emit for <see cref="Order"/>.</summary>
internal static class OrderHydration
{
    private const string InternalAuditType =
        "Torpor.Spikes.Ordering.InternalAudit, Torpor.Spikes.Ordering";

    private const string InternalCustomerReferenceType =
        "Torpor.Spikes.Ordering.InternalLazyRef`1[[Torpor.Spikes.Ordering.Customer, Torpor.Spikes.Ordering]], Torpor.Spikes.Ordering";

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern Order Create();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
    public static extern ref OrderId Id(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_status")]
    public static extern ref OrderStatus Status(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_total")]
    public static extern ref Money Total(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Number>k__BackingField")]
    public static extern ref string Number(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lines")]
    public static extern ref IList<OrderLine> Lines(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_billingContact")]
    public static extern ref Ordering.LazyLoading.LazyRef<Customer, CustomerId> BillingContact(
        Order order
    );

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_shippingContact")]
    public static extern ref LazyRuntime.LazyRef<Customer, CustomerId> ShippingContact(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_approver")]
    public static extern ref LazyRuntime.LazyRef<Customer, CustomerId> Approver(Order order);

    // The specification's original design: the field type is an internal struct of the domain.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_customer")]
    [return: UnsafeAccessorType(InternalCustomerReferenceType)]
    public static extern ref object InternalCustomer(Order order);

    // Option D: the field type is an internal class of the domain.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_audit")]
    [return: UnsafeAccessorType(InternalAuditType)]
    public static extern ref object InternalAudit(Order order);

    // Control: the same type name works where UnsafeAccessorType is supported (a constructor).
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    [return: UnsafeAccessorType(InternalAuditType)]
    public static extern object CreateInternalAudit();
}
