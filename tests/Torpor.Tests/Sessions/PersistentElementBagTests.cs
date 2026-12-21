using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

public sealed class PersistentElementBagTests
{
    [Test]
    public async Task AddedBagCopiesFixedArrayAndStartsModifiedWithEmptyBaseline()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        var source = new[] { "alpha", "beta" };
        IList<string> field = source;

        var bag = PersistentElementBag<string>.AdoptAdded(ref field, owner, loader);

        await Assert.That(bag.IsInitialized).IsTrue();
        await Assert.That(bag.Modified).IsTrue();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.Empty);
        await Assert.That(loader.Loads).IsEqualTo(0);

        bag.Add("gamma");

        await Assert.That(source.Length).IsEqualTo(2);
        await Assert.That(bag.Count).IsEqualTo(3);
    }

    [Test]
    public async Task ClearOnEmptyLoadedBagAndRemoveAbsentDoNotMarkModified()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true) { Next = [] };

        var empty = PersistentElementBag<string>.Hydrated(owner, loader);

        empty.Clear();

        await Assert.That(empty.IsInitialized).IsTrue();
        await Assert.That(empty.StoredRows).IsEqualTo(StoredRowsState.Empty);
        await Assert.That(empty.Modified).IsFalse();
        await Assert.That(empty.Remove("missing")).IsFalse();
        await Assert.That(empty.Modified).IsFalse();

        loader.Next = ["vip"];

        var nonEmpty = PersistentElementBag<string>.Hydrated(owner, loader);

        await Assert.That(nonEmpty.Remove("absent")).IsFalse();
        await Assert.That(nonEmpty.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);
        await Assert.That(nonEmpty.Modified).IsFalse();
        await Assert.That(nonEmpty.Remove("vip")).IsTrue();
        await Assert.That(nonEmpty.Modified).IsTrue();
    }

    [Test]
    public async Task NullReferenceElementIsRejectedByAddInsertAndIndexer()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true)
        {
            Next = ["ok"],
        };

        var bag = PersistentElementBag<string>.Hydrated(owner, loader);

        await Assert.That(() => bag.Add(null!)).Throws<ArgumentNullException>();
        await Assert.That(loader.Loads).IsEqualTo(0);
        await Assert.That(() => bag.Insert(0, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => bag[0] = null!).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AddOnUnloadedBagLoadsFirstAndAllowsDuplicates()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true)
        {
            Next = ["vip"],
        };

        var bag = PersistentElementBag<string>.Hydrated(owner, loader);

        bag.Add("vip");

        await Assert.That(loader.Loads).IsEqualTo(1);
        await Assert.That(bag.Count).IsEqualTo(2);
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);
        await Assert.That(bag.Modified).IsTrue();
    }

    [Test]
    public async Task RebaselineUnloadsModifiedBagAndKeepsUnmodifiedBagInitialized()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true) { Next = ["a"] };

        var clean = PersistentElementBag<string>.Hydrated(owner, loader);

        _ = clean.Count;
        clean.Rebaseline();

        await Assert.That(clean.IsInitialized).IsTrue();
        await Assert.That(clean.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);

        var dirty = PersistentElementBag<string>.Hydrated(owner, loader);

        dirty.Add("b");
        dirty.Rebaseline();

        await Assert.That(dirty.IsInitialized).IsFalse();
        await Assert.That(dirty.Modified).IsFalse();
        await Assert.That(dirty.StoredRows).IsEqualTo(StoredRowsState.Unknown);
    }

    [Test]
    public async Task SharedBagIsRefusedAndReplacingUnloadedBagForcesUnknownStoredRows()
    {
        var ownerA = new object();
        var ownerB = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        IList<string> fieldA = ["a"];
        var bagA = PersistentElementBag<string>.AdoptAdded(ref fieldA, ownerA, loader);
        IList<string> fieldB = bagA;

        await Assert
            .That(() => PersistentElementBag<string>.Adopt(ref fieldB, ownerB, loader))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("shared");

        IList<string> replaced = new[] { "x" };
        var adopted = PersistentElementBag<string>.Adopt(ref replaced, ownerB, loader);

        await Assert.That(adopted.Modified).IsTrue();
        await Assert.That(adopted.StoredRows).IsEqualTo(StoredRowsState.Unknown);
        adopted.Add("y");
        await Assert.That(adopted.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AcceptUpdatesStoredRowsOnlyForNonRemovedInitializedOwner()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        IList<string> field = ["a"];
        var bag = PersistentElementBag<string>.AdoptAdded(ref field, owner, loader);

        bag.Accept(ownerRemoved: false);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);

        bag.Clear();
        bag.Accept(ownerRemoved: false);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.Empty);

        bag.Add("b");
        bag.Accept(ownerRemoved: true);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.Empty);
    }

    [Test]
    public async Task DetachKeepsInitializedBagReadableAndRefusesUninitializedBag()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true)
        {
            Next = ["kept"],
        };

        var loaded = PersistentElementBag<string>.Hydrated(owner, loader);

        _ = loaded.Count;
        loaded.Detach();

        await Assert.That(loaded[0]).IsEqualTo("kept");

        var unloaded = PersistentElementBag<string>.Hydrated(owner, loader);

        unloaded.Detach();

        await Assert.That(() => unloaded.Count).Throws<LazyInitializationException>();
    }

    private sealed class FakeLoader(Type ownerType, string collection, bool optimisticLock)
        : ElementCollectionLoader<string>(ownerType, collection, optimisticLock)
    {
        public int Loads { get; private set; }

        public List<string> Next { get; set; } = [];

        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override LazyInitializationException Evicted(object owner) =>
            LazyInitializationException.Evicted(typeof(string), Collection, 1, OwnerType);

        internal override List<string> Load(object owner)
        {
            Loads++;

            return [.. Next];
        }

        internal override ValueTask<List<string>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => new(Load(owner));
    }
}
