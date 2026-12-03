using System;
using System.Threading.Tasks;
using Torpor.Spikes.AotAccess.Hydration;
using Torpor.Spikes.AotAccess.Loading;
using Torpor.Spikes.Ordering;

namespace Torpor.Spikes.AotAccess;

/// <summary>
/// Spec §2.3 promises zero-allocation lazy references: storing a value-type foreign key and calling
/// the loader must not box, and accessing a loaded reference must not allocate.
/// </summary>
public sealed class LazyReferenceAllocationTests
{
    [Test]
    public async Task OptionBLoadsWithoutAllocating()
    {
        var contact = new Customer("Ana");
        var loader = new RecordingLoader<Customer, CustomerId>(contact);

        // Warm-up: first calls resolve types and generic dictionaries, which may allocate once.
        _ = OrderingReference(loader).BillingContact;

        var order = OrderingReference(loader);

        var allocated = AllocatedBytesDuring(() =>
        {
            GC.KeepAlive(order.BillingContact);
            GC.KeepAlive(order.BillingContact);
        });

        // One load for the warm-up order, one for the measured order: the second read was cached.
        await Assert.That(allocated).IsEqualTo(0L);
        await Assert.That(loader.Loads).IsEqualTo(2);
    }

    [Test]
    public async Task OptionCLoadsWithoutAllocating()
    {
        var contact = new Customer("Bia");
        var loader = new RecordingLoader<Customer, CustomerId>(contact);

        _ = RuntimeReference(loader).ShippingContact;

        var order = RuntimeReference(loader);

        var allocated = AllocatedBytesDuring(() =>
        {
            GC.KeepAlive(order.ShippingContact);
            GC.KeepAlive(order.ShippingContact);
        });

        // One load for the warm-up order, one for the measured order: the second read was cached.
        await Assert.That(allocated).IsEqualTo(0L);
        await Assert.That(loader.Loads).IsEqualTo(2);
    }

    private static Order OrderingReference(RecordingLoader<Customer, CustomerId> loader)
    {
        var order = OrderHydration.Create();
        var contactId = CustomerId.From(Guid.NewGuid());

        ref var reference = ref OrderHydration.BillingContact(order);
        OrderingLazyRefHydration<Customer, CustomerId>.Id(ref reference) = contactId;
        OrderingLazyRefHydration<Customer, CustomerId>.Loader(ref reference) = loader.Load;

        return order;
    }

    private static Order RuntimeReference(RecordingLoader<Customer, CustomerId> loader)
    {
        var order = OrderHydration.Create();
        var contactId = CustomerId.From(Guid.NewGuid());

        ref var reference = ref OrderHydration.ShippingContact(order);
        RuntimeLazyRefHydration<Customer, CustomerId>.Id(ref reference) = contactId;
        RuntimeLazyRefHydration<Customer, CustomerId>.Loader(ref reference) = loader.Load;

        return order;
    }

    private static long AllocatedBytesDuring(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        action();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
