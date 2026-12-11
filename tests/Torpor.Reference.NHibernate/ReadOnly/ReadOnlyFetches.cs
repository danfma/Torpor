using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using NHibernate.Transform;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Shipments;
using Torpor.NHibernateReference.Versions;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes what a read-only query loads beyond its root (ADR-0032, Decision 4, rule R1: the mode
/// belongs to the call, not to the graph): the members a fetch join of the query loads are read-only,
/// and a lazy collection initialized later loads its members in the session's default mode, whatever
/// the mode of its owner. A lazy reference differs: the query creates its proxy in the query's mode,
/// and initializing the proxy keeps that mode, not the session's default. Each test uses identifiers
/// of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyFetches(ReferenceDatabase database)
{
    [Test]
    public async Task AFetchJoinOfAReadOnlyCriteriaLoadsReadOnlyMembers()
    {
        var id = await SeedLedgerWithEntriesAsync(2);

        using var session = database.LedgerSessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var ledger = session
            .CreateCriteria<Ledger>()
            .Add(Restrictions.IdEq(id))
            .Fetch(SelectMode.Fetch, "_entries")
            .SetResultTransformer(Transformers.DistinctRootEntity)
            .SetReadOnly(true)
            .UniqueResult<Ledger>();

        await Assert.That(NHibernateUtil.IsInitialized(ledger.Entries)).IsTrue();
        await Assert.That(session.IsReadOnly(ledger)).IsTrue();
        await Assert.That(ledger.Entries.Count).IsEqualTo(2);
        await Assert.That(ledger.Entries.All(session.IsReadOnly)).IsTrue();
    }

    [Test]
    public async Task ALazyCollectionOfAReadOnlyOwnerLoadsWritableMembersByDefault()
    {
        var id = await SeedLedgerWithEntriesAsync(2);

        using var session = database.LedgerSessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var ledger = ByCriteria(session, id, readOnly: true);

        await Assert.That(NHibernateUtil.IsInitialized(ledger.Entries)).IsFalse();

        NHibernateUtil.Initialize(ledger.Entries);

        await Assert.That(session.IsReadOnly(ledger)).IsTrue();
        await Assert.That(ledger.Entries.Count).IsEqualTo(2);
        await Assert.That(ledger.Entries.Any(session.IsReadOnly)).IsFalse();
    }

    [Test]
    public async Task ALazyCollectionOfAWritableOwnerLoadsReadOnlyMembersUnderDefaultReadOnly()
    {
        var id = await SeedLedgerWithEntriesAsync(2);

        using var session = database.LedgerSessions.OpenSession();

        session.DefaultReadOnly = true;

        using var transaction = session.BeginTransaction();
        var ledger = ByCriteria(session, id, readOnly: false);

        NHibernateUtil.Initialize(ledger.Entries);

        await Assert.That(session.IsReadOnly(ledger)).IsFalse();
        await Assert.That(ledger.Entries.Count).IsEqualTo(2);
        await Assert.That(ledger.Entries.All(session.IsReadOnly)).IsTrue();
    }

    [Test]
    public async Task ALazyReferenceOfAReadOnlyEntityIsAReadOnlyProxyThatStaysReadOnlyWhenInitialized()
    {
        var id = Guid.NewGuid();
        var carrierId = Guid.NewGuid();

        await database.SeedCarrierAsync(carrierId, "Acme");
        await database.SeedShipmentAsync(id, carrierId, "_carrier");

        using var session = database.ShipmentSessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var shipment = session
            .CreateCriteria<Shipment>()
            .Add(Restrictions.IdEq(id))
            .SetReadOnly(true)
            .UniqueResult<Shipment>();
        var carrier = shipment.Carrier!;

        await Assert.That(NHibernateUtil.IsInitialized(carrier)).IsFalse();
        await Assert.That(session.IsReadOnly(carrier)).IsTrue();

        NHibernateUtil.Initialize(carrier);

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(carrier)).IsTrue();
    }

    private static Ledger ByCriteria(ISession session, Guid id, bool readOnly) =>
        session
            .CreateCriteria<Ledger>()
            .Add(Restrictions.IdEq(id))
            .SetReadOnly(readOnly)
            .UniqueResult<Ledger>();

    private async Task<Guid> SeedLedgerWithEntriesAsync(int entries)
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.LedgerTable} (id, version, name) VALUES ($1, 5, 'seed')",
            id
        );

        for (var entry = 0; entry < entries; entry++)
        {
            await database.ExecuteAsync(
                $"INSERT INTO {LedgerMapping.EntryTable} (id, ledger_id) VALUES ($1, $2)",
                Guid.NewGuid(),
                id
            );
        }

        return id;
    }
}
