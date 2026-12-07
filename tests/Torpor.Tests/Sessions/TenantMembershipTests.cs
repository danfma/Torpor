using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

public sealed class TenantMembershipTests
{
    [Test]
    [Arguments(Cascade.None, CascadeMode.Added)]
    [Arguments(Cascade.None, CascadeMode.Loaded)]
    [Arguments(Cascade.DeleteOrphans, CascadeMode.Loaded)]
    [Arguments(Cascade.All, CascadeMode.Removed)]
    [Arguments(Cascade.All, CascadeMode.Forgotten)]
    internal async Task NonPersistingMembershipCannotAssignTenant(Cascade cascade, CascadeMode mode)
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var session = new NoLoaderSession { TenantIdentifier = tenant };
        var model =
            new EntityModel<TenantWidget, int, TenantWidgetSnapshot, TenantWidgetPersistence>();
        var tracker = model.CreateTracker(Widgets.Statements(model.Shape), 0, session);
        var pass = new CollectionCascadePass(new Members(tracker));
        var visit = new CollectionCascade(pass, new object(), mode, new Loaders(cascade));
        var child = new TenantWidget(7, default, "unadmitted");
        IList<TenantWidget> members = new List<TenantWidget> { child };

        await Assert
            .That(() => visit.Visit(0, ref members, 1, static _ => new BackReference<int>(1)))
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(child.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(7, out _)).IsFalse();
    }

    private sealed class Members(EntityTracker<TenantWidget, int> tracker) : ICascadeTrackers
    {
        public bool HasCollectionOwners => true;

        public ICascadeMembers<TChild> MembersOf<TChild>()
            where TChild : class => (ICascadeMembers<TChild>)(object)tracker;

        public void CascadeCollections(CollectionCascadePass pass) { }
    }

    private sealed class Loaders(Cascade cascade) : ICollectionLoaders
    {
        public CollectionLoader<TChild> Collection<TChild>(int index)
            where TChild : class => new UnreadLoader<TChild>(cascade);
    }

    private sealed class UnreadLoader<TChild>(Cascade cascade)
        : CollectionLoader<TChild>(typeof(object), "members", cascade)
        where TChild : class
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override IList<TChild> Load(object owner) =>
            throw new InvalidOperationException("Unexpected collection I/O.");

        internal override ValueTask<IList<TChild>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Unexpected collection I/O.");
    }
}
