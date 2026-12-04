using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.NativeSql;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.Flushing;

/// <summary>
/// Observes <see cref="FlushMode.Always"/>, <see cref="FlushMode.Commit"/> and
/// <see cref="FlushMode.Manual"/> before a native SQL statement and at commit, and a flush mode
/// changed in the middle of a session.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class FlushModesAtQueryAndCommit(ReferenceDatabase database)
{
    [Test]
    public async Task AlwaysFlushesInsideATransactionBeforeAQueryWithNoQuerySpace()
    {
        using var session = database.Sessions.OpenSession();

        session.FlushMode = FlushMode.Always;

        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert.That(NativeParcelSql.CountRows(session, id)).IsEqualTo(1L);
    }

    [Test]
    public async Task AlwaysDoesNotFlushOutsideATransaction()
    {
        using var session = database.Sessions.OpenSession();

        session.FlushMode = FlushMode.Always;

        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.CountRows(session, id, ParcelMapping.Table))
            .IsEqualTo(0L);
    }

    [Test]
    public async Task CommitDoesNotFlushBeforeAQueryButFlushesAtCommit()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            session.FlushMode = FlushMode.Commit;

            using var transaction = session.BeginTransaction();

            session.Save(Parcel.Labelled(id, "new"));

            await Assert
                .That(NativeParcelSql.CountRows(session, id, ParcelMapping.Table))
                .IsEqualTo(0L);

            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("new");
    }

    [Test]
    public async Task ManualDoesNotFlushBeforeAQueryNorAtCommit()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            session.FlushMode = FlushMode.Manual;

            using var transaction = session.BeginTransaction();

            session.Save(Parcel.Labelled(id, "new"));

            await Assert
                .That(NativeParcelSql.CountRows(session, id, ParcelMapping.Table))
                .IsEqualTo(0L);

            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsNull();
    }

    [Test]
    public async Task ManualKeepsTheChangesPendingAfterACommitForALaterFlush()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            session.FlushMode = FlushMode.Manual;

            using (var first = session.BeginTransaction())
            {
                session.Save(Parcel.Labelled(id, "new"));
                first.Commit();
            }

            await Assert.That(await database.CommittedLabelAsync(id)).IsNull();

            using var second = session.BeginTransaction();

            session.Flush();
            second.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("new");
    }

    [Test]
    public async Task AutoFlushesAtCommit()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Save(Parcel.Labelled(id, "new"));
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("new");
    }

    [Test]
    public async Task TheModeCanChangeInTheMiddleOfASession()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.FlushMode = FlushMode.Manual;
        session.Save(Parcel.Labelled(id, "new"));

        var beforeTheChange = NativeParcelSql.CountRows(session, id, ParcelMapping.Table);

        session.FlushMode = FlushMode.Auto;

        var afterTheChange = NativeParcelSql.CountRows(session, id, ParcelMapping.Table);

        await Assert.That(beforeTheChange).IsEqualTo(0L);
        await Assert.That(afterTheChange).IsEqualTo(1L);
    }
}
