using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes <c>ISession.SetReadOnly(entity, bool)</c> and <c>IsReadOnly(entity)</c> (ADR-0032,
/// Decision 5): making an instance read-only drops its loaded state, so a change made before is not
/// written; making it writable takes its current state as the loaded state, so a change made while
/// it was read-only is not written either, and only a later change is. Each test uses a parcel of
/// its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class InstanceReadOnlyMode(ReferenceDatabase database)
{
    [Test]
    public async Task SetReadOnlyTrueDropsAChangeMadeWhileTheInstanceWasWritable()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = session.Get<Parcel>(id);

            parcel.Relabel("changed");
            session.SetReadOnly(parcel, true);

            await Assert.That(session.IsReadOnly(parcel)).IsTrue();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task SetReadOnlyFalseAfterAChangeDoesNotWriteThatChange()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

            parcel.Relabel("changed");
            session.SetReadOnly(parcel, false);

            await Assert.That(session.IsReadOnly(parcel)).IsFalse();
            await Assert.That(session.IsDirty()).IsFalse();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task AChangeMadeAfterSetReadOnlyFalseIsWritten()
    {
        var id = await SeedAsync();

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

            parcel.Relabel("while read-only");
            session.SetReadOnly(parcel, false);
            parcel.Relabel("after");
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("after");
    }

    [Test]
    public async Task IsReadOnlyOfAnInstanceTheSessionDoesNotHoldThrowsTransientObjectException()
    {
        using var session = database.Sessions.OpenSession();
        var parcel = Parcel.Labelled(Guid.NewGuid(), "new");

        await Assert
            .That(() => session.IsReadOnly(parcel))
            .ThrowsExactly<TransientObjectException>();
        await Assert
            .That(() => session.SetReadOnly(parcel, true))
            .ThrowsExactly<TransientObjectException>();
    }

    private async Task<Guid> SeedAsync()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        return id;
    }
}
