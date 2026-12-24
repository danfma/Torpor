using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions;

public sealed class ElementCollectionFetchTests
{
    [Test]
    public async Task FetchDeduplicatesOwnersByKeyAndCopiesListsForDuplicateInstances()
    {
        var edge = new ElementCollectionEdge<Owner, int>(
            TableName.From("owner_scores"),
            KeyColumns.Of("owner_id"),
            [new ColumnDefinition("score", typeof(int), isNullable: false)],
            "_scores",
            BatchSize.One,
            static owner => owner.Scores,
            static (reader, ordinals) => reader.GetInt32(ordinals[0]),
            static (value, sink) => sink.Add(value)
        );
        var loader = new StubLoader(typeof(Owner), "_scores", allowDatabaseTypes: true);
        var ownerA1 = new Owner(1);
        var ownerA2 = new Owner(1);
        var ownerB = new Owner(2);

        ownerA1.Scores = PersistentElementBag<int>.Hydrated(ownerA1, loader);
        ownerA2.Scores = PersistentElementBag<int>.Hydrated(ownerA2, loader);
        ownerB.Scores = PersistentElementBag<int>.Hydrated(ownerB, loader);

        var source = new StubFetchSource();
        var fetch = new ElementCollectionFetch<int>(
            source,
            loader,
            edge,
            new FetchSelects("single", "array", edge.ForeignKey, new OwnerKey()),
            NoTenantBinder.Instance
        );

        fetch.Execute([ownerA1, ownerA2, ownerB], staging: null);
        fetch.Fill();

        await Assert.That(source.LastRequest.AllowDatabaseTypes).IsTrue();
        await Assert.That(source.LastRequest.Touched).IsSameReferenceAs(ownerA1);
        await Assert.That(source.LastRequest.Candidates.Count).IsEqualTo(1);
        await Assert.That(source.LastRequest.Candidates[0]).IsSameReferenceAs(ownerB);

        await Assert.That(ownerA1.Scores.Count).IsEqualTo(2);
        await Assert.That(ownerA2.Scores.Count).IsEqualTo(2);
        await Assert.That(ownerB.Scores.Count).IsEqualTo(1);
        await Assert.That(ownerA1.Scores[0]).IsEqualTo(10);
        await Assert.That(ownerA2.Scores[0]).IsEqualTo(10);
        await Assert.That(ownerB.Scores[0]).IsEqualTo(20);

        ownerA1.Scores.Add(99);
        await Assert.That(ownerA2.Scores.Count).IsEqualTo(2);
    }

    private sealed class Owner(int id)
    {
        public int Id { get; } = id;

        public IList<int> Scores { get; set; } = new List<int>();
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) => sink.Add(((Owner)owner).Id);

        public void BindForInsert(object owner, ParameterSink sink) => sink.Add(((Owner)owner).Id);

        public object Identify(object owner) => ((Owner)owner).Id;
    }

    private sealed class StubLoader(Type ownerType, string collection, bool allowDatabaseTypes)
        : ElementCollectionLoader<int>(ownerType, collection, optimisticLock: true, new())
    {
        internal override bool AllowDatabaseTypes => allowDatabaseTypes;

        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override LazyInitializationException Evicted(object owner) =>
            LazyInitializationException.Evicted(typeof(int), Collection, 1, OwnerType);

        internal override List<int> Load(object owner) => [];

        internal override ValueTask<List<int>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => new([]);
    }

    private sealed class StubFetchSource : IElementCollectionFetchSource
    {
        public CollectionBatchRequest LastRequest { get; private set; }

        public List<TElement>[] FetchElements<TElement>(
            CollectionBatchRequest request,
            ElementCollectionEdge edge,
            ITenantBinder ownerTenant
        )
        {
            LastRequest = request;

            return
            [
                [.. (TElement[])(object)new[] { 10, 11 }],
                [.. (TElement[])(object)new[] { 20 }],
            ];
        }

        public ValueTask<List<TElement>[]> FetchElementsAsync<TElement>(
            CollectionBatchRequest request,
            ElementCollectionEdge edge,
            ITenantBinder ownerTenant,
            CancellationToken cancellationToken
        ) => new(FetchElements<TElement>(request, edge, ownerTenant));
    }
}
