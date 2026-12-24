using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

public sealed class TenantMembershipTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CompiledMembershipDoesNotAllocatePerProbe(bool scoped)
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var member = new TenantWidget(1, tenant.Value, "member");
        var global = new Widget("global", "member");

        var model =
            new EntityModel<TenantWidget, int, TenantWidgetSnapshot, TenantWidgetPersistence>();

        var globalModel = new EntityModel<Widget, string, WidgetSnapshot, WidgetPersistence>();

        for (var index = 0; index < 1024; index++)
        {
            _ = scoped
                ? model.HasValidMembership(member, tenant)
                : globalModel.HasValidMembership(global, null);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var index = 0; index < 1024; index++)
        {
            _ = scoped
                ? model.HasValidMembership(member, tenant)
                : globalModel.HasValidMembership(global, null);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(allocated).IsEqualTo(0);
    }

    [Test]
    internal void UnmodifiedGlobalMembershipSkipsPerMemberProbes()
    {
        var owner = new object();
        var loader = new UnreadLoader<object>(Cascade.Persist);
        var pass = new CollectionCascadePass(new GlobalMembers());

        var visit = new CollectionCascade(
            pass,
            owner,
            CascadeMode.Loaded,
            new FixedLoaders(loader)
        );

        var members =
            (IList<object>)
                new PersistentBag<object>(owner, loader, [new object()], modified: false);

        visit.Visit(0, ref members, 1, static _ =>
            throw new InvalidOperationException("Unexpected back-reference walk.")
        );
    }

    [Test]
    internal async Task InvalidPersistBackReferenceCannotFillTenantOrAdmitChild()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var session = new NoLoaderSession { TenantIdentifier = tenant };

        var model =
            new EntityModel<TenantWidget, int, TenantWidgetSnapshot, TenantWidgetPersistence>();

        var tracker = model.CreateTracker(Widgets.Statements(model.Shape), 0, session);
        var pass = new CollectionCascadePass(new Members(tracker));

        var visit = new CollectionCascade(
            pass,
            new object(),
            CascadeMode.Added,
            new Loaders(Cascade.Persist)
        );

        var child = new TenantWidget(7, default, "unadmitted");
        var members = (IList<TenantWidget>)new List<TenantWidget> { child };

        await Assert
            .That(() => visit.Visit(0, ref members, 1, static _ => new BackReference<int>(2)))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Set both sides");

        await Assert.That(child.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(7, ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    [Arguments(Cascade.None, CascadeMode.Added)]
    [Arguments(Cascade.None, CascadeMode.Loaded)]
    [Arguments(Cascade.DeleteOrphans, CascadeMode.Loaded)]
    internal async Task NonPersistingMembershipCannotAssignTenant(Cascade cascade, CascadeMode mode)
    {
        var tracker = CreateTracker();
        var child = new TenantWidget(7, default, "unadmitted");

        await Assert
            .That(() => Visit(tracker, child, cascade, mode))
            .ThrowsExactly<TenantMismatchException>()
            .WithMessageContaining(
                "during collection membership. For a new untracked child with an empty tenant, call session.Add(child) before using a collection that does not cascade Persist"
            );

        await Assert.That(child.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(7, ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    [Arguments(CascadeMode.Removed)]
    [Arguments(CascadeMode.Forgotten)]
    internal async Task RemovedOwnerMembershipDoesNotAdviseAddingTheChild(CascadeMode mode)
    {
        var tracker = CreateTracker();
        var child = new TenantWidget(7, default, "unadmitted");

        var exception = await Assert
            .That(() => Visit(tracker, child, Cascade.All, mode))
            .ThrowsExactly<TenantMismatchException>();

        await Assert
            .That(exception!.Message)
            .Contains(
                "during collection membership of a removed owner. The owner is being deleted, so adding the child cannot help: take the child out of the collection before deleting the owner"
            );

        await Assert.That(exception.Message).DoesNotContain("session.Add");
        await Assert.That(child.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(7, ReadMode.NoPromotion, out _)).IsFalse();
    }

    private static EntityTracker<TenantWidget, int> CreateTracker()
    {
        var session = new NoLoaderSession
        {
            TenantIdentifier = TenantIdentifier.From(Guid.NewGuid()),
        };

        var model =
            new EntityModel<TenantWidget, int, TenantWidgetSnapshot, TenantWidgetPersistence>();

        return model.CreateTracker(Widgets.Statements(model.Shape), 0, session);
    }

    private static void Visit(
        EntityTracker<TenantWidget, int> tracker,
        TenantWidget child,
        Cascade cascade,
        CascadeMode mode
    )
    {
        var pass = new CollectionCascadePass(new Members(tracker));
        var visit = new CollectionCascade(pass, new object(), mode, new Loaders(cascade));
        IList<TenantWidget> members = new List<TenantWidget> { child };

        visit.Visit(0, ref members, 1, static _ => new BackReference<int>(1));
    }

    private sealed class Members(EntityTracker<TenantWidget, int> tracker) : ICascadeTrackers
    {
        public bool NeedsCascadePass => true;

        public bool RefusesTenant<TChild>(TChild child)
            where TChild : class =>
            CollectionMembership.RefusesTenant((TenantWidget)(object)child, tracker);

        public ICascadeMembers<TChild> MembersOf<TChild>()
            where TChild : class => (ICascadeMembers<TChild>)(object)tracker;

        public ICascadeMembers<TChild>? ExistingMembersOf<TChild>()
            where TChild : class => MembersOf<TChild>();

        public void CascadeCollections(ICollectionVisitor visitor) { }

        public void CascadeCollections(ICollectionInspection inspection) { }

        public bool MarkVersionDue(object owner) => false;

        public void VerifyOwnerLinks() { }

        public void ResetNewOwnerLinks() { }

        public void ResetElementWrites() { }

        public void AcceptElementWrites() { }

        public void RejectElementWrites() { }

        public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
            where TChild : class => throw new InvalidOperationException("Unexpected owner links.");

        public IOwnerLinks<TChild>? ExistingOwnerLinksOf<TChild>()
            where TChild : class => null;

        public IJoinWriteRecorder EnsureJoins() => throw new NotSupportedException();
    }

    private sealed class GlobalMembers : ICascadeTrackers, ICascadeMembers<object>
    {
        public bool NeedsCascadePass => true;
        public bool RequiresMembershipVerification => false;

        bool ICascadeTrackers.RefusesTenant<TChild>(TChild child) => false;

        public ICascadeMembers<TChild> MembersOf<TChild>()
            where TChild : class => (ICascadeMembers<TChild>)(object)this;

        public ICascadeMembers<TChild>? ExistingMembersOf<TChild>()
            where TChild : class => MembersOf<TChild>();

        public void CascadeCollections(ICollectionVisitor visitor) { }

        public void CascadeCollections(ICollectionInspection inspection) { }

        public bool MarkVersionDue(object owner) => false;

        public void VerifyOwnerLinks() { }

        public void ResetNewOwnerLinks() { }

        public void ResetElementWrites() { }

        public void AcceptElementWrites() { }

        public void RejectElementWrites() { }

        public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
            where TChild : class => throw new InvalidOperationException("Unexpected owner links.");

        public IOwnerLinks<TChild>? ExistingOwnerLinksOf<TChild>()
            where TChild : class => null;

        public bool HasValidMembership(object entity) =>
            throw new InvalidOperationException("Unexpected global membership probe.");

        public EntityStanding StandingOf(object entity) =>
            throw new InvalidOperationException("Unexpected standing probe.");

        public void EnsureMembership(object entity, string operation) =>
            throw new InvalidOperationException("Unexpected global membership probe");

        public void Add(object entity) =>
            throw new InvalidOperationException("Unexpected admission.");

        public bool Delete(object entity) =>
            throw new InvalidOperationException("Unexpected delete.");

        public void CascadeForgotten(object entity, CollectionCascadePass pass) =>
            throw new InvalidOperationException("Unexpected forgotten cascade.");

        public IJoinWriteRecorder EnsureJoins() => throw new NotSupportedException();
    }

    private sealed class FixedLoaders(CollectionLoader<object> loader) : ICollectionLoaders
    {
        public CollectionLoader<TChild> Collection<TChild>(int index)
            where TChild : class => (CollectionLoader<TChild>)(object)loader;

        public bool Holds(int index, object loader) => false;

        public bool HoldsManyToMany(int index, object loader) => false;

        public CollectionLoader<TTarget> ManyToMany<TTarget>(int index)
            where TTarget : class => throw new NotSupportedException();
    }

    private sealed class Loaders(Cascade cascade) : ICollectionLoaders
    {
        public CollectionLoader<TChild> Collection<TChild>(int index)
            where TChild : class => new UnreadLoader<TChild>(cascade);

        public bool Holds(int index, object loader) => false;

        public bool HoldsManyToMany(int index, object loader) => false;

        public CollectionLoader<TTarget> ManyToMany<TTarget>(int index)
            where TTarget : class => throw new NotSupportedException();
    }

    private sealed class UnreadLoader<TChild>(Cascade cascade)
        : CollectionLoader<TChild>(typeof(object), "members", cascade, optimisticLock: true)
        where TChild : class
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<TChild> Load(object owner) =>
            throw new InvalidOperationException("Unexpected collection I/O.");

        internal override ValueTask<List<TChild>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Unexpected collection I/O.");
    }
}
