using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.Reference.NHibernate.Database;
using Torpor.Reference.NHibernate.Parcels;

namespace Torpor.Reference.NHibernate.Flushing;

/// <summary>
/// Observes when <see cref="FlushMode.Auto"/>, NHibernate's default, flushes a pending change before
/// a native SQL statement: inside and outside an explicit transaction, with and without declared
/// query spaces. Each test saves or changes one parcel of its own, so tests run in parallel.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class AutoFlushBeforeNativeSql(ReferenceDatabase database)
{
    [Test]
    public async Task ASessionStartsInAutoMode()
    {
        using var session = database.Sessions.OpenSession();

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Auto);
    }

    [Test]
    public async Task InsideATransactionAQueryWithNoQuerySpaceDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert.That(NativeParcelSql.CountRows(session, id)).IsEqualTo(0L);
    }

    [Test]
    public async Task InsideATransactionAQuerySynchronizedOnTheTableFlushes()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.CountRows(session, id, ParcelMapping.Table))
            .IsEqualTo(1L);
    }

    [Test]
    public async Task InsideATransactionAQuerySynchronizedOnAnotherTableDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.CountRows(session, id, ParcelMapping.UnrelatedTable))
            .IsEqualTo(0L);
    }

    [Test]
    public async Task InsideATransactionAnEntityQueryFlushesTheEntityTable()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();
        var parcel = Parcel.Labelled(id, "new");

        session.Save(parcel);

        var loaded = NativeParcelSql.Entities(session, id);

        await Assert.That(loaded.Count).IsEqualTo(1);
        await Assert.That(loaded[0]).IsSameReferenceAs(parcel);
    }

    [Test]
    public async Task InsideATransactionAQuerySynchronizedOnTheTableFlushesADirtyEntity()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();

        session.Get<Parcel>(id).Relabel("changed");

        await Assert.That(NativeParcelSql.Label(session, id)).IsEqualTo("seeded");
        await Assert
            .That(NativeParcelSql.Label(session, id, ParcelMapping.Table))
            .IsEqualTo("changed");
    }

    [Test]
    public async Task InsideATransactionACommandWithNoQuerySpaceDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert.That(NativeParcelSql.Relabel(session, id, "by command")).IsEqualTo(0);
    }

    [Test]
    public async Task InsideATransactionACommandSynchronizedOnTheTableFlushes()
    {
        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.Relabel(session, id, "by command", ParcelMapping.Table))
            .IsEqualTo(1);
    }

    [Test]
    public async Task OutsideATransactionAQuerySynchronizedOnTheTableDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.CountRows(session, id, ParcelMapping.Table))
            .IsEqualTo(0L);
    }

    [Test]
    public async Task OutsideATransactionAnEntityQueryDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert.That(NativeParcelSql.Entities(session, id).Count).IsEqualTo(0);
    }

    [Test]
    public async Task OutsideATransactionACommandSynchronizedOnTheTableDoesNotFlush()
    {
        using var session = database.Sessions.OpenSession();
        var id = Guid.NewGuid();

        session.Save(Parcel.Labelled(id, "new"));

        await Assert
            .That(NativeParcelSql.Relabel(session, id, "by command", ParcelMapping.Table))
            .IsEqualTo(0);
    }
}
