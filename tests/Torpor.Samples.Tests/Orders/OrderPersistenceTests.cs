using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;
using Ordering.Persistence.Orders;

namespace Torpor.Samples.Tests.Orders;

public sealed class OrderPersistenceTests
{
    [Test]
    public async Task ReadsColumnsInMappingOrder()
    {
        // String comparison instead of IsEquivalentTo, which is not AOT-compatible.
        await Assert
            .That(string.Join(",", OrderPersistence.Columns))
            .IsEqualTo("id,number,status,notes,placed_at,version,total_amount,total_currency");
    }

    [Test]
    public async Task ColumnsCannotBeModified()
    {
        var columns = OrderPersistence.Columns;

        await Assert.That(columns is string[]).IsFalse();
        await Assert.That(columns is IList<string> { IsReadOnly: true }).IsTrue();
    }

    [Test]
    public async Task HydratesEveryMappedField()
    {
        var id = Guid.NewGuid();
        var placedAt = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        using var reader = OrderRows.Single(id, "placed", "fragile", placedAt);

        var order = OrderPersistence.Hydrate(reader);

        await Assert.That(order.Id).IsEqualTo(OrderId.From(id));
        await Assert.That(order.Number).IsEqualTo(OrderNumber.From("2026-0001"));
        await Assert.That(order.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(order.Notes).IsEqualTo("fragile");
        await Assert.That(order.PlacedAt).IsEqualTo(placedAt);
        await Assert.That(order.Version).IsEqualTo(3);
        await Assert.That(order.Total.Amount).IsEqualTo(10.5m);

        // Read through CurrencyCodeConverter, which normalizes "brl" with CurrencyCode.From.
        await Assert.That(order.Total.Currency).IsEqualTo(CurrencyCode.From("BRL"));
    }

    [Test]
    public async Task HydratesNullColumnsAsNull()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);

        var order = OrderPersistence.Hydrate(reader);

        await Assert.That(order.Notes).IsNull();
        await Assert.That(order.PlacedAt).IsNull();
    }

    [Test]
    public async Task IsCleanRightAfterCapture()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);

        var snapshot = OrderPersistence.Capture(order);

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsFalse();
    }

    [Test]
    public async Task BecomesDirtyWhenBusinessCodeChangesState()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);
        var snapshot = OrderPersistence.Capture(order);

        order.Place(DateTimeOffset.UnixEpoch);

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsTrue();
    }

    [Test]
    public async Task BecomesDirtyWhenValueObjectChanges()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);
        var snapshot = OrderPersistence.Capture(order);

        order.Reprice(Money.From(11m, CurrencyCode.From("BRL")));

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsTrue();
    }

    [Test]
    public async Task BecomesDirtyWhenNotesChange()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);
        var snapshot = OrderPersistence.Capture(order);

        order.Annotate("fragile");

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsTrue();
    }

    [Test]
    public async Task BecomesDirtyWhenNumberChanges()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);
        var snapshot = OrderPersistence.Capture(order);

        // Number is init-only: the domain cannot change it after creation, only a field write can.
        NumberField(order) = OrderNumber.From("2026-0002");

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsTrue();
    }

    [Test]
    public async Task BecomesDirtyWhenVersionChanges()
    {
        using var reader = OrderRows.Single(Guid.NewGuid(), "draft", notes: null, placedAt: null);
        var order = OrderPersistence.Hydrate(reader);
        var snapshot = OrderPersistence.Capture(order);

        // The persistence layer maintains the version; the domain exposes it read-only.
        VersionField(order)++;

        await Assert.That(OrderPersistence.IsDirty(order, snapshot)).IsTrue();
    }

    [Test]
    public async Task VerifiesMatchingMapping()
    {
        await Assert.That(OrderPersistence.Verify).ThrowsNothing();
    }

    [Test]
    public async Task VerifiesEveryMappingOfTheAssembly()
    {
        await Assert.That(global::Ordering.Persistence.TorporMappings.VerifyAll).ThrowsNothing();
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Number>k__BackingField")]
    private static extern ref OrderNumber NumberField(Order order);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
    private static extern ref int VersionField(VersionedEntity entity);
}
