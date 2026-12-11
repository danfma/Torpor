using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes the identity map across modes (ADR-0032, Decision 5): one instance per identifier, whose
/// mode is the mode of the load that first met it. A read-only query that meets a writable instance
/// returns it writable, and a writable <c>Get</c> or query that meets a read-only instance returns it
/// read-only (no promotion, which ADR-0032 deviates from). A refresh keeps the mode. Each test uses a
/// parcel of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyIdentity(ReferenceDatabase database)
{
    [Test]
    public async Task AReadOnlyQueryReturnsTheWritableInstanceAlreadyLoadedAndLeavesItWritable()
    {
        var id = await SeedAsync();

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var parcel = session.Get<Parcel>(id);

            parcel.Relabel("changed");

            var again = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true);

            await Assert.That(again).IsSameReferenceAs(parcel);
            await Assert.That(session.IsReadOnly(parcel)).IsFalse();

            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("changed");
    }

    [Test]
    public async Task AWritableGetReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true);
            var again = session.Get<Parcel>(id);

            await Assert.That(again).IsSameReferenceAs(parcel);
            await Assert.That(session.IsReadOnly(again)).IsTrue();

            again.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task AWritableQueryReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByNativeSql(session, id, readOnly: true);
            var again = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: false)!;

            await Assert.That(again).IsSameReferenceAs(parcel);
            await Assert.That(session.IsReadOnly(again)).IsTrue();

            again.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task ARefreshOverwritesAReadOnlyInstanceAndKeepsItReadOnly()
    {
        var id = await SeedAsync();

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

        parcel.Relabel("changed");
        session.Refresh(parcel);

        await Assert.That(parcel.Label).IsEqualTo("seeded");
        await Assert.That(session.IsReadOnly(parcel)).IsTrue();
    }

    private async Task<Guid> SeedAsync()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        return id;
    }
}
