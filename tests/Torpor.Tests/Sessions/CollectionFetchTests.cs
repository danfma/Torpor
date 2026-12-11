using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

public sealed class CollectionFetchTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AForeignLoaderIsSkippedEvenWhenTheBagHasTheRightOwner(bool asynchronous)
    {
        var parent = new Parent();
        var loader = new Loader();
        var foreignLoader = new Loader();
        var bag = new PersistentBag<Child>(parent, foreignLoader, null, false);

        parent.Children = bag;

        var fetch = new CollectionFetch<Child>(
            new NoLoaderSession(),
            loader,
            CollectionFieldReader.For<Parent, Child>(static owner => owner.Children),
            new FetchSelects("scalar", "array", KeyColumns.Of("parent_id"), new OwnerKey()),
            default
        );

        if (asynchronous)
        {
            await fetch.ExecuteAsync([parent], null, CancellationToken.None);
        }
        else
        {
            fetch.Execute([parent], null);
        }

        fetch.Fill();

        await Assert.That(bag.IsInitialized).IsFalse();
        await Assert.That(parent.Children).IsSameReferenceAs(bag);
    }

    private sealed class Parent
    {
        public IList<Child> Children { get; set; } = new List<Child>();
    }

    private sealed class Child;

    private sealed class Loader()
        : CollectionLoader<Child>(typeof(Parent), "Children", Cascade.None, optimisticLock: true)
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<Child> Load(object owner) => [];

        internal override ValueTask<List<Child>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<List<Child>>([]);
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) => sink.Add(1);

        public void BindForInsert(object owner, ParameterSink sink) => sink.Add(1);

        public object Identify(object owner) => 1;
    }
}
