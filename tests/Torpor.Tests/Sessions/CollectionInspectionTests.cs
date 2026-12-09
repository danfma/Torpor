using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;
using TUnit.Core;

namespace Torpor.Tests.Sessions;

public sealed class CollectionInspectionTests
{
    [Test]
    [Arguments(EntityStanding.New)]
    [Arguments(EntityStanding.Loaded)]
    [Arguments(EntityStanding.Removed)]
    internal async Task UnmodifiedMembershipSkipsStandingOwnerAndBackReferenceProbes(
        EntityStanding standing
    )
    {
        var owner = new object();
        var member = new object();
        var trackers = new InspectionMembers();
        var loader = new InspectionLoader(Cascade.Persist, new InspectionOwnerKey());

        var field =
            (IList<object>)new PersistentBag<object>(owner, loader, [member], modified: false);

        var references = new List<object>();

        trackers.Standings.Add(member, standing);
        trackers.Owners.Add(member, owner);

        var inspection = new CollectionWriteInspection(trackers);

        var visit = new CollectionCascade(
            inspection,
            owner,
            CascadeMode.Loaded,
            new InspectionLoaders(loader)
        );

        visit.Visit(0, ref field, 1, child =>
        {
            references.Add(child);

            return new BackReference<int>(2);
        });

        await Assert.That(inspection.HasWrites).IsFalse();
        await Assert.That(references.Count).IsEqualTo(0);
        await Assert.That(trackers.StandingReads).IsEqualTo(0);
        await Assert.That(trackers.OwnerReads).IsEqualTo(0);
        await Assert.That(trackers.UnseenReads).IsEqualTo(0);
    }

    [Test]
    [Arguments(EntityStanding.New)]
    [Arguments(EntityStanding.Loaded)]
    [Arguments(EntityStanding.Removed)]
    internal async Task InspectionOnlyVisitsLoadedOwners(EntityStanding standing)
    {
        using var session = OpenCollectionSession(loaded: standing != EntityStanding.New);
        var visitor = new StoppingCollectionVisitor(stopsAfterFirst: false);

        if (standing == EntityStanding.New)
        {
            StoppingCollectionVisitor.AddNewOwner(session);
        }

        if (standing == EntityStanding.Removed)
        {
            session.Delete(session.Get<NonPersistingBasket, int>(1)!);
            session.Delete(session.Get<NonPersistingBasket, int>(2)!);
        }

        visitor.Inspect(session);

        await Assert.That(visitor.Owners).IsEqualTo(standing == EntityStanding.Loaded ? 2 : 0);
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.Persist)]
    internal async Task WriteMembershipVerifiesARefusedTenantOnlyOnce(Cascade cascade)
    {
        var owner = new object();
        var member = new object();
        var trackers = new InspectionMembers { RefusesMembership = true };
        var loader = new InspectionLoader(cascade);

        var field =
            (IList<object>)new PersistentBag<object>(owner, loader, [member], modified: true);

        trackers.Standings.Add(member, EntityStanding.Loaded);

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Loaded,
            new InspectionLoaders(loader)
        );

        await Assert
            .That(() => flush.Visit(0, ref field, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Refused tenant membership");

        await Assert.That(trackers.MembershipReads).IsEqualTo(1);
        await Assert.That(trackers.Admissions).IsEqualTo(0);
    }

    [Test]
    public async Task LeavingASourceWithoutOrphanDeletionDoesNotMakeAKeyOwnedMoveClean()
    {
        var sourceOwner = new object();
        var targetOwner = new object();
        var member = new object();
        var trackers = new InspectionMembers();
        var sourceLoader = new InspectionLoader(Cascade.Persist);

        var targetLoader = new InspectionLoader(
            Cascade.All | Cascade.DeleteOrphans,
            new InspectionOwnerKey()
        );

        var source = new PersistentBag<object>(
            sourceOwner,
            sourceLoader,
            [member],
            modified: false
        );

        var target =
            (IList<object>)
                new PersistentBag<object>(targetOwner, targetLoader, [], modified: false);

        trackers.Standings.Add(member, EntityStanding.Loaded);
        trackers.Owners.Add(member, sourceOwner);
        source.Remove(member);
        target.Add(member);

        var inspection = new CollectionWriteInspection(trackers);

        var visit = new CollectionCascade(
            inspection,
            targetOwner,
            CascadeMode.Loaded,
            new InspectionLoaders(targetLoader)
        );

        visit.Visit(0, ref target, 1);

        await Assert.That(inspection.HasWrites).IsTrue();
        await Assert.That(trackers.OwnerOf(member)).IsSameReferenceAs(sourceOwner);
        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.Links).IsEqualTo(0);

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            targetOwner,
            CascadeMode.Loaded,
            new InspectionLoaders(targetLoader)
        );

        await Assert
            .That(() => flush.Visit(0, ref target, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("cannot move");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BothVisitorsUseTheLoaderIdentityInTheUnreadFieldGate(bool foreign)
    {
        var owner = new object();
        var loader = new InspectionLoader(Cascade.Persist);
        var bagLoader = foreign ? new InspectionLoader(Cascade.Persist) : loader;
        var loaders = new InspectionLoaders(loader);
        var trackers = new InspectionMembers();

        var field =
            (IList<object>)new PersistentBag<object>(owner, bagLoader, null, modified: false);

        var inspection = new CollectionWriteInspection(trackers);
        var visit = new CollectionCascade(inspection, owner, CascadeMode.Loaded, loaders);

        visit.Visit(0, ref field, 1);

        await Assert.That(loaders.HoldsCalls).IsEqualTo(1);
        await Assert.That(inspection.HasWrites).IsFalse();
        await Assert.That(((PersistentBag<object>)field).Loader).IsSameReferenceAs(bagLoader);

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Loaded,
            loaders
        );

        flush.Visit(0, ref field, 1);

        await Assert.That(loaders.HoldsCalls).IsEqualTo(2);
        await Assert.That(((PersistentBag<object>)field).Loader).IsSameReferenceAs(loader);
        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.Links).IsEqualTo(0);
    }

    [Test]
    public async Task ADuplicateNewInstanceIsAdmittedAndLinkedOnce()
    {
        var owner = new object();
        var member = new object();
        var trackers = new InspectionMembers();

        var loader = new InspectionLoader(
            Cascade.All | Cascade.DeleteOrphans,
            new InspectionOwnerKey()
        );

        var field = (IList<object>)new List<object> { member, member };

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Added,
            new InspectionLoaders(loader)
        );

        flush.Visit(0, ref field, 1);

        await Assert.That(trackers.Admissions).IsEqualTo(1);
        await Assert.That(trackers.Links).IsEqualTo(1);
    }

    [Test]
    public async Task ARemovedMemberAfterANewMemberPreventsEveryAdmission()
    {
        var owner = new object();
        var fresh = new object();
        var removed = new object();
        var trackers = new InspectionMembers();
        var loader = new InspectionLoader(Cascade.Persist);
        var field = (IList<object>)new List<object> { fresh, removed };

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Added,
            new InspectionLoaders(loader)
        );

        trackers.Standings.Add(removed, EntityStanding.Removed);

        await Assert
            .That(() => flush.Visit(0, ref field, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("that the session deleted");

        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.StandingOf(fresh)).IsEqualTo(EntityStanding.Untracked);
    }

    [Test]
    public async Task ACompletedVisitorStopsBeforeTheNextTrackedOwner()
    {
        using var session = OpenCollectionSession();
        var visitor = new StoppingCollectionVisitor();

        visitor.Inspect(session);

        await Assert.That(visitor.Owners).IsEqualTo(1);
    }

    private static ISession OpenCollectionSession(bool loaded = true)
    {
        var tenant = Guid.NewGuid();
        var driver = new ScriptedDriver { ReaderFor = _ => CollectionOwnerRow(1, tenant) };

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new RecordingBinder(),
            new ScriptedDataSource(driver)
        );

        var factory = SessionFactory.Create(provider, catalog =>
        {
            catalog.Add<
                NonPersistingBasketPersistence,
                NonPersistingBasket,
                int,
                NonPersistingBasketSnapshot
            >();

            catalog.Add<
                NonPersistingItemPersistence,
                NonPersistingItem,
                int,
                NonPersistingItemSnapshot
            >();
        });

        var session = factory.OpenSession(TenantIdentifier.From(tenant));

        if (loaded)
        {
            _ = session.Get<NonPersistingBasket, int>(1);
            driver.ReaderFor = _ => CollectionOwnerRow(2, tenant);
            _ = session.Get<NonPersistingBasket, int>(2);
        }

        return session;
    }

    private static DataTableReader CollectionOwnerRow(int id, Guid tenant)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Rows.Add(id, tenant);

        return table.CreateDataReader();
    }
}
