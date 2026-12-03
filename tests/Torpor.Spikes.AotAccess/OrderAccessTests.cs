using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Spikes.AotAccess.Hydration;
using Torpor.Spikes.Ordering;

namespace Torpor.Spikes.AotAccess;

public sealed class OrderAccessTests
{
    [Test]
    public async Task CreatesEntityThroughPrivateConstructor()
    {
        var order = OrderHydration.Create();

        await Assert.That(order.Number).IsEqualTo(string.Empty);
        await Assert.That(order.Status).IsEqualTo(OrderStatus.Draft);
    }

    [Test]
    public async Task WritesReadonlyField()
    {
        var order = OrderHydration.Create();
        var id = OrderId.From(Guid.NewGuid());

        OrderHydration.Id(order) = id;

        await Assert.That(order.Id).IsEqualTo(id);
    }

    [Test]
    public async Task WritesInitOnlyPropertyBackingField()
    {
        var order = OrderHydration.Create();

        OrderHydration.Number(order) = "2026-0001";

        await Assert.That(order.Number).IsEqualTo("2026-0001");
    }

    [Test]
    public async Task HydratedStateBypassesBusinessRules()
    {
        var order = OrderHydration.Create();

        OrderHydration.Status(order) = OrderStatus.Placed;

        await Assert.That(order.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(order.Place).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RebuildsValueObjectWithoutRevalidating()
    {
        var order = OrderHydration.Create();

        OrderHydration.Total(order) = MoneyHydration.Create(10m, "brl");

        // Money.From would have upper-cased the currency: the private constructor did not run it.
        await Assert.That(order.Total.Currency).IsEqualTo("brl");
        await Assert.That(order.Total.Amount).IsEqualTo(10m);
    }

    [Test]
    public async Task ReplacesCollectionField()
    {
        var order = OrderHydration.Create();
        var persistentLines = new TrackingList<OrderLine> { new("Book", 2) };

        OrderHydration.Lines(order) = persistentLines;

        await Assert.That(ReferenceEquals(order.Lines, persistentLines)).IsTrue();
        await Assert.That(order.Lines).Count().IsEqualTo(1);
    }

    [Test]
    public async Task WritesFieldOfGenericEntityOverReferenceType()
    {
        var attachment = AttachmentHydration<byte[]>.Create();
        var content = new byte[] { 1, 2, 3 };

        AttachmentHydration<byte[]>.Content(attachment) = content;

        await Assert.That(ReferenceEquals(attachment.Content, content)).IsTrue();
    }

    [Test]
    public async Task WritesFieldOfGenericEntityOverValueType()
    {
        var attachment = AttachmentHydration<int>.Create();

        AttachmentHydration<int>.Content(attachment) = 42;

        await Assert.That(attachment.Content).IsEqualTo(42);
    }

    // Stand-in for Torpor's future PersistentList<T>.
    private sealed class TrackingList<T> : List<T> { }
}
