using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes <c>ISession.DefaultReadOnly</c> (ADR-0032, Decision 1): the mode of every later load that
/// does not say otherwise, which a query's <c>SetReadOnly(false)</c> overrides, which leaves the
/// entities already loaded in their mode when it changes, and which does not apply to an entity the
/// application saves. Each test uses a parcel of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class DefaultReadOnlySessions(ReferenceDatabase database)
{
    [Test]
    public async Task ASessionStartsWritableAndGetLoadsAWritableEntity()
    {
        var id = await SeedAsync();

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(session.Get<Parcel>(id))).IsFalse();
    }

    [Test]
    public async Task UnderDefaultReadOnlyGetLoadsAReadOnlyEntityWhoseChangeIsNotWritten()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.Sessions))
        {
            session.DefaultReadOnly = true;

            using var transaction = session.BeginTransaction();
            var parcel = session.Get<Parcel>(id);

            await Assert.That(session.IsReadOnly(parcel)).IsTrue();

            parcel.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", ParcelMapping.Table)).IsEqualTo(-1);
        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task UnderDefaultReadOnlyACriteriaWithoutAModeLoadsAReadOnlyEntity()
    {
        var id = await SeedAsync();

        using var session = database.Sessions.OpenSession();

        session.DefaultReadOnly = true;

        using var transaction = session.BeginTransaction();

        await Assert
            .That(session.IsReadOnly(ReadOnlyParcelQueries.ByCriteria(session, id)!))
            .IsTrue();
    }

    [Test]
    public async Task UnderDefaultReadOnlyACriteriaThatSetsReadOnlyFalseLoadsAWritableEntity()
    {
        var id = await SeedAsync();

        using (var session = database.Sessions.OpenSession())
        {
            session.DefaultReadOnly = true;

            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: false)!;

            await Assert.That(session.IsReadOnly(parcel)).IsFalse();

            parcel.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("changed");
    }

    [Test]
    public async Task UnderDefaultReadOnlyANativeQueryThatSetsReadOnlyFalseLoadsAWritableEntity()
    {
        var id = await SeedAsync();

        using (var session = database.Sessions.OpenSession())
        {
            session.DefaultReadOnly = true;

            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByNativeSql(session, id, readOnly: false)!;

            await Assert.That(session.IsReadOnly(parcel)).IsFalse();

            parcel.Relabel("changed");
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsEqualTo("changed");
    }

    [Test]
    public async Task ChangingTheDefaultLeavesTheEntitiesAlreadyLoadedInTheirMode()
    {
        var writableId = await SeedAsync();
        var readOnlyId = await SeedAsync();

        using var session = database.Sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var writable = session.Get<Parcel>(writableId);

        session.DefaultReadOnly = true;

        var readOnly = session.Get<Parcel>(readOnlyId);

        session.DefaultReadOnly = false;

        await Assert.That(session.IsReadOnly(writable)).IsFalse();
        await Assert.That(session.IsReadOnly(readOnly)).IsTrue();
    }

    [Test]
    public async Task UnderDefaultReadOnlyASavedEntityIsWritable()
    {
        var id = Guid.NewGuid();

        using (var session = database.Sessions.OpenSession())
        {
            session.DefaultReadOnly = true;

            using var transaction = session.BeginTransaction();
            var parcel = Parcel.Labelled(id, "new");

            session.Save(parcel);
            session.Flush();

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
