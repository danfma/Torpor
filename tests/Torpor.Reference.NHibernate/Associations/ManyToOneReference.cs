using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Shipments;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.Associations;

/// <summary>
/// Observes the many-to-one defaults ADR-0008 states for NHibernate: the foreign key column, a
/// missing target, a lazy load after the session is closed and an unsaved parent at flush. Each
/// test uses identifiers of its own, so tests run in parallel.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ManyToOneReference(ReferenceDatabase database)
{
    [Test]
    public async Task TheForeignKeyColumnDefaultsToTheMemberNameAsMapped()
    {
        var columns = await database.ColumnsOfAsync(ShipmentMapping.ShipmentTable);

        await Assert.That(columns).IsEquivalentTo(["id", "_carrier"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ALazyReferenceToAMissingRowThrowsObjectNotFoundWhenItIsRead()
    {
        var id = Guid.NewGuid();

        await database.SeedShipmentAsync(id, Guid.NewGuid(), "_carrier");

        using var session = database.ShipmentSessions.OpenSession();

        var carrier = session.Get<Shipment>(id).Carrier!;

        // Loading the shipment asks nothing of the carrier: the reference is an uninitialized proxy.
        await Assert.That(NHibernateUtil.IsInitialized(carrier)).IsFalse();
        await Assert.That(() => carrier.Name).Throws<ObjectNotFoundException>();
    }

    [Test]
    public async Task ALazyReferenceReadAfterTheSessionIsClosedThrowsLazyInitialization()
    {
        var id = Guid.NewGuid();
        var carrierId = Guid.NewGuid();

        await database.SeedCarrierAsync(carrierId, "Acme");
        await database.SeedShipmentAsync(id, carrierId, "_carrier");

        Carrier carrier;

        using (var session = database.ShipmentSessions.OpenSession())
        {
            carrier = session.Get<Shipment>(id).Carrier!;
        }

        await Assert.That(NHibernateUtil.IsInitialized(carrier)).IsFalse();
        await Assert
            .That(() => carrier.Name)
            .Throws<LazyInitializationException>()
            .WithMessageContaining("no Session");
    }

    [Test]
    public async Task ALoadedReferenceKeepsWorkingAfterTheSessionIsClosed()
    {
        var id = Guid.NewGuid();
        var carrierId = Guid.NewGuid();

        await database.SeedCarrierAsync(carrierId, "Acme");
        await database.SeedShipmentAsync(id, carrierId, "_carrier");

        Carrier carrier;

        using (var session = database.ShipmentSessions.OpenSession())
        {
            carrier = session.Get<Shipment>(id).Carrier!;

            await Assert.That(carrier.Name).IsEqualTo("Acme");
        }

        await Assert.That(carrier.Name).IsEqualTo("Acme");
    }

    [Test]
    public async Task AnUnsavedCarrierWithAnAssignedKeyDoesNotFailTheFlushOfItsShipment()
    {
        var shipmentId = Guid.NewGuid();
        var carrierId = Guid.NewGuid();

        using (var session = database.ShipmentSessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Save(Shipment.SentBy(shipmentId, Carrier.Named(carrierId, "Unsaved")));
            transaction.Commit();
        }

        await Assert
            .That(await database.RowExistsAsync(ShipmentMapping.ShipmentTable, shipmentId))
            .IsTrue();
        await Assert
            .That(await database.RowExistsAsync(ShipmentMapping.CarrierTable, carrierId))
            .IsFalse();
    }
}
