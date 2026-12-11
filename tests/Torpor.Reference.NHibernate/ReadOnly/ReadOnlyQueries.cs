using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes a read-only query (ADR-0032, Decision 1): <c>ICriteria.SetReadOnly(true)</c> and
/// <c>IQuery.SetReadOnly(true)</c> on a native entity query load entities the session never
/// dirty-checks, so a change made in memory to one of them is ignored without notice: the commit
/// sends no <c>UPDATE</c> and <c>IsDirty</c> answers <see langword="false"/>. Each test uses a parcel
/// of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyQueries(ReferenceDatabase database)
{
    [Test]
    public async Task AReadOnlyCriteriaLoadsAReadOnlyEntity()
    {
        var id = await SeedAsync();

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

        await Assert.That(session.IsReadOnly(parcel)).IsTrue();
        await Assert.That(session.DefaultReadOnly).IsFalse();
    }

    [Test]
    public async Task AChangeToAnEntityOfAReadOnlyCriteriaIsNotWritten()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

            parcel.Relabel("changed");

            await Assert.That(session.IsDirty()).IsFalse();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task AReadOnlyNativeQueryLoadsAReadOnlyEntity()
    {
        var id = await SeedAsync();

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var parcel = ReadOnlyParcelQueries.ByNativeSql(session, id, readOnly: true)!;

        await Assert.That(session.IsReadOnly(parcel)).IsTrue();
    }

    [Test]
    public async Task AChangeToAnEntityOfAReadOnlyNativeQueryIsNotWritten()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByNativeSql(session, id, readOnly: true)!;

            parcel.Relabel("changed");

            await Assert.That(session.IsDirty()).IsFalse();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task AChangeToAnEntityOfAWritableCriteriaIsWritten()
    {
        var id = await SeedAsync();

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: false)!;

            await Assert.That(session.IsReadOnly(parcel)).IsFalse();

            parcel.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("changed");
    }

    private async Task<Guid> SeedAsync()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        return id;
    }
}
