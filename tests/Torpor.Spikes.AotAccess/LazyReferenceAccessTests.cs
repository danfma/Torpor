using System;
using System.Threading.Tasks;
using Torpor.Spikes.AotAccess.Hydration;
using Torpor.Spikes.AotAccess.Loading;
using Torpor.Spikes.Invoicing;
using Torpor.Spikes.Ordering;
using Torpor.Spikes.Shipping;

namespace Torpor.Spikes.AotAccess;

/// <summary>Where can the lazy-reference struct live so generated infrastructure code can fill it?</summary>
public sealed class LazyReferenceAccessTests
{
    [Test]
    public async Task OptionAInternalStructWithInternalsVisibleTo()
    {
        var invoice = InvoiceHydration.Create();
        var payer = new Payer("ACME");

        ref var reference = ref InvoiceHydration.Payer(invoice);
        InvoicingLazyRefHydration<Payer>.Value(ref reference) = payer;
        InvoicingLazyRefHydration<Payer>.IsLoaded(ref reference) = true;

        await Assert.That(ReferenceEquals(invoice.Payer, payer)).IsTrue();
    }

    [Test]
    public async Task OptionBLoadsOnFirstAccessOnly()
    {
        var contact = new Customer("Ana");
        var contactId = CustomerId.From(Guid.NewGuid());
        var loader = new RecordingLoader<Customer, CustomerId>(contact);
        var order = OrderHydration.Create();

        ref var reference = ref OrderHydration.BillingContact(order);
        OrderingLazyRefHydration<Customer, CustomerId>.Id(ref reference) = contactId;
        OrderingLazyRefHydration<Customer, CustomerId>.Loader(ref reference) = loader.Load;

        await Assert.That(order.BillingContactId).IsEqualTo(contactId);
        await Assert.That(loader.Loads).IsEqualTo(0);
        await Assert.That(ReferenceEquals(order.BillingContact, contact)).IsTrue();
        await Assert.That(ReferenceEquals(order.BillingContact, contact)).IsTrue();
        await Assert.That(loader.Loads).IsEqualTo(1);
        await Assert.That(loader.LastId).IsEqualTo(contactId);
    }

    [Test]
    public async Task OptionBCoexistsAcrossDomainAssemblies()
    {
        var carrier = new Carrier("Correios");
        var carrierId = CarrierId.From(Guid.NewGuid());
        var loader = new RecordingLoader<Carrier, CarrierId>(carrier);
        var shipment = ShipmentHydration.Create();

        ref var reference = ref ShipmentHydration.Carrier(shipment);
        ShippingLazyRefHydration<Carrier, CarrierId>.Id(ref reference) = carrierId;
        ShippingLazyRefHydration<Carrier, CarrierId>.Loader(ref reference) = loader.Load;

        await Assert.That(ReferenceEquals(shipment.Carrier, carrier)).IsTrue();
        await Assert.That(loader.LastId).IsEqualTo(carrierId);
    }

    [Test]
    public async Task OptionCLoadsOnFirstAccessOnly()
    {
        var contact = new Customer("Bia");
        var contactId = CustomerId.From(Guid.NewGuid());
        var loader = new RecordingLoader<Customer, CustomerId>(contact);
        var order = OrderHydration.Create();

        ref var reference = ref OrderHydration.ShippingContact(order);
        RuntimeLazyRefHydration<Customer, CustomerId>.Id(ref reference) = contactId;
        RuntimeLazyRefHydration<Customer, CustomerId>.Loader(ref reference) = loader.Load;

        await Assert.That(ReferenceEquals(order.ShippingContact, contact)).IsTrue();
        await Assert.That(ReferenceEquals(order.ShippingContact, contact)).IsTrue();
        await Assert.That(loader.Loads).IsEqualTo(1);
        await Assert.That(loader.LastId).IsEqualTo(contactId);
    }

    [Test]
    public async Task OptionCAcceptsEagerlyFetchedValue()
    {
        var contact = new Customer("Caio");
        var order = OrderHydration.Create();

        ref var reference = ref OrderHydration.ShippingContact(order);
        RuntimeLazyRefHydration<Customer, CustomerId>.Value(ref reference) = contact;

        await Assert.That(ReferenceEquals(order.ShippingContact, contact)).IsTrue();
    }

    [Test]
    public async Task ReadonlyFieldReloadsOnEveryAccess()
    {
        var approver = new Customer("Duda");
        var loader = new RecordingLoader<Customer, CustomerId>(approver);
        var order = OrderHydration.Create();

        ref var reference = ref OrderHydration.Approver(order);
        RuntimeLazyRefHydration<Customer, CustomerId>.Loader(ref reference) = loader.Load;

        _ = order.Approver;
        _ = order.Approver;

        // The getter caches into a defensive copy, so every read calls the loader (silent N+1).
        await Assert.That(loader.Loads).IsEqualTo(2);
    }
}
