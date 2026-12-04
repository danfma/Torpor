using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.NativeSql;

/// <summary>
/// Observes what native SQL does to the session's state: entity rows meeting the identity map, a
/// native command leaving loaded entities stale, and a failed statement inside a transaction.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class NativeSqlAndTheSessionState(ReferenceDatabase database)
{
    [Test]
    public async Task AnEntityQueryReturnsTheLoadedInstanceWithoutOverwritingIt()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using var session = database.Sessions.OpenSession();

        session.FlushMode = FlushMode.Manual;

        using var transaction = session.BeginTransaction();
        var parcel = session.Get<Parcel>(id);

        parcel.Relabel("in memory");

        var loaded = NativeParcelSql.Entities(session, id);

        await Assert.That(loaded.Count).IsEqualTo(1);
        await Assert.That(loaded[0]).IsSameReferenceAs(parcel);
        await Assert.That(parcel.Label).IsEqualTo("in memory");
    }

    [Test]
    public async Task ANativeCommandLeavesALoadedEntityStale()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var parcel = session.Get<Parcel>(id);

        var changed = NativeParcelSql.Relabel(session, id, "by command", ParcelMapping.Table);

        await Assert.That(changed).IsEqualTo(1);
        await Assert.That(parcel.Label).IsEqualTo("seeded");
        await Assert.That(session.Get<Parcel>(id).Label).IsEqualTo("seeded");
    }

    /// <summary>
    /// What this observes depends on PostgreSQL and Npgsql as much as on NHibernate: PostgreSQL
    /// aborts a transaction after a failed statement and answers its <c>COMMIT</c> with a rollback,
    /// which Npgsql does not report as an error. NHibernate adds no check of its own.
    /// </summary>
    /// <returns>A task that completes with the observation.</returns>
    [Test]
    public async Task AFailedStatementInsideATransactionLetsCommitRunAndCommitsNothing()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Save(Parcel.Labelled(id, "new"));
            session.Flush();

            await Assert
                .That(() => session.CreateSQLQuery("SELECT * FROM no_such_table").List())
                .Throws<HibernateException>();

            await Assert.That(transaction.Commit).ThrowsNothing();
            await Assert.That(transaction.WasCommitted).IsTrue();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsNull();
    }
}
