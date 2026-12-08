using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

/// <summary>The one loader handle an entity's persistence receives (ADR-0008, Decision 3).</summary>
public sealed class AssociationLoadersTests
{
    private static readonly EntityAssociations TwoReferences = EntityAssociations.Create([
        new ManyToOneEdge(typeof(Customer), "customer_id"),
        new ManyToOneEdge(typeof(Customer), "billing_customer_id"),
    ]);

    [Test]
    public async Task AnEntityWithoutAssociationsAnswersNoReference()
    {
        var loaders = AssociationLoaders.For(new Session(), typeof(Order), EntityAssociations.None);

        await Assert.That(loaders).IsSameReferenceAs(AssociationLoaders.None);
        await Assert
            .That(() => loaders.Reference<Customer, int>(0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no many-to-one reference at index 0");
    }

    [Test]
    public async Task AnIndexPastTheDeclaredReferencesIsAnErrorNamingTheEntity()
    {
        var loaders = AssociationLoaders.For(new Session(), typeof(Order), TwoReferences);

        await Assert
            .That(() => loaders.Reference<Customer, int>(2))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Order))
            .And.WithMessageContaining("declares 2");
    }

    [Test]
    public async Task EachReferenceHasOneLoaderForTheWholeSession()
    {
        var loaders = AssociationLoaders.For(new Session(), typeof(Order), TwoReferences);

        var first = loaders.Reference<Customer, int>(0);

        await Assert.That(loaders.Reference<Customer, int>(0)).IsSameReferenceAs(first);
        await Assert.That(loaders.Reference<Customer, int>(1)).IsNotSameReferenceAs(first);
    }

    [Test]
    public async Task AskingAReferenceForAnotherTypeThanItsLoaderIsAnErrorNotAReplacement()
    {
        var loaders = AssociationLoaders.For(new Session(), typeof(Order), TwoReferences);
        var first = loaders.Reference<Customer, int>(0);

        await Assert
            .That(() => loaders.Reference<Customer, long>(0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Order))
            .And.WithMessageContaining("index 0");
        await Assert.That(loaders.Reference<Customer, int>(0)).IsSameReferenceAs(first);
    }

    [Test]
    public async Task ALoaderGetsTheTargetThroughTheSession()
    {
        var customer = new Customer();
        var session = new Session { Rows = { [7] = customer } };
        var loader = AssociationLoaders
            .For(session, typeof(Order), TwoReferences)
            .Reference<Customer, int>(0);

        await Assert.That(loader(7)).IsSameReferenceAs(customer);
    }

    [Test]
    public async Task ALoaderThatFindsNoRowThrowsObjectNotFound()
    {
        var loader = AssociationLoaders
            .For(new Session(), typeof(Order), TwoReferences)
            .Reference<Customer, int>(0);

        await Assert.That(() => loader(9)).Throws<ObjectNotFoundException>();
    }

    [Test]
    public async Task ALoaderOfADisposedSessionThrowsLazyInitialization()
    {
        var session = new Session { IsDisposed = true };
        var loader = AssociationLoaders
            .For(session, typeof(Order), TwoReferences)
            .Reference<Customer, int>(0);

        await Assert
            .That(() => loader(1))
            .Throws<LazyInitializationException>()
            .WithMessageContaining(nameof(Customer))
            .And.WithMessageContaining(nameof(Order));
    }

    private sealed class Customer;

    private sealed class Order;

    private sealed class Session : ILoaderSession
    {
        public Dictionary<int, object> Rows { get; } = [];

        public bool IsDisposed { get; set; }

        public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier => null;

        public void LinkOwner<TChild>(
            TChild child,
            object owner,
            Torpor.Sessions.Loading.ICollectionOwnerKey ownerKey
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public void EnsureChild<TChild>(TChild child)
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public TEntity? Get<TEntity, TId>(TId id)
            where TEntity : class
            where TId : notnull, IEquatable<TId> =>
            Rows.GetValueOrDefault((int)(object)id) as TEntity;

        public List<TChild> ReadChildren<TChild>(
            string select,
            ICollectionOwnerKey ownerKey,
            object owner
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public void ThrowIfCannotLoad() =>
            throw new NotSupportedException("This session loads no collection.");

        public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public List<TChild>[] FetchChildren<TChild>(
            CollectionBatchRequest request,
            CallStaging? staging
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
            CollectionBatchRequest request,
            CallStaging? staging,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
            CollectionBatchRequest request,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public ValueTask<List<TChild>> ReadChildrenAsync<TChild>(
            string select,
            ICollectionOwnerKey ownerKey,
            object owner,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");
    }
}
