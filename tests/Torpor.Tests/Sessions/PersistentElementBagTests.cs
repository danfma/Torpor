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
    public async Task AddedBagCopiesFixedArrayAndStartsModifiedWithUnknownBaseline()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        var source = new[] { "alpha", "beta" };
        IList<string> field = source;

        var bag = PersistentElementBag<string>.AdoptAdded(ref field, owner, loader);

        await Assert.That(bag.IsInitialized).IsTrue();
        await Assert.That(bag.Modified).IsTrue();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.Unknown);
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
    public async Task AcceptUpdatesStoredRowsForInitializedOwner()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        IList<string> field = ["a"];
        var bag = PersistentElementBag<string>.AdoptAdded(ref field, owner, loader);

        bag.Accept(ownerIsAdded: false);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);

        bag.Clear();
        bag.Accept(ownerIsAdded: false);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.Empty);

        var unloadedLoader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        var unloaded = PersistentElementBag<string>.Hydrated(owner, unloadedLoader);

        unloaded.Accept(ownerIsAdded: false);

        await Assert.That(unloaded.Modified).IsFalse();
        await Assert.That(unloaded.StoredRows).IsEqualTo(StoredRowsState.Unknown);
    }

    [Test]
    public async Task RowsFilledAfterAReplacementAreNotTakenAsStale()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        var bag = PersistentElementBag<string>.Hydrated(owner, loader);

        loader.Written(owner, replaced: true);
        bag.FillLoaded(["a"]);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);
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
        loader.OwnerGone(owner);

        await Assert.That(loaded[0]).IsEqualTo("kept");

        var unloaded = PersistentElementBag<string>.Hydrated(owner, loader);

        loader.OwnerGone(owner);

        await Assert.That(() => unloaded.Count).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task AdoptAndAdoptAddedValidateNonNullElementsAndCopyMutableLists()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true);
        IList<string> withNull = ["a", null!];

        await Assert
            .That(() => PersistentElementBag<string>.EnsureAdoptable(withNull, owner, loader))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => PersistentElementBag<string>.AdoptAdded(ref withNull, owner, loader))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => PersistentElementBag<string>.Adopt(ref withNull, owner, loader))
            .Throws<ArgumentNullException>();

        var callerList = new List<string> { "a" };
        IList<string> addedField = callerList;
        var addedBag = PersistentElementBag<string>.AdoptAdded(ref addedField, owner, loader);

        callerList.Add(null!);
        await Assert.That(addedBag.Count).IsEqualTo(1);
        await Assert.That(addedBag[0]).IsEqualTo("a");

        var adoptCallerList = new List<string> { "x" };
        IList<string> adoptedField = adoptCallerList;
        var adoptedBag = PersistentElementBag<string>.Adopt(ref adoptedField, owner, loader);

        adoptCallerList.Add("mutated");
        await Assert.That(adoptedBag.Count).IsEqualTo(1);
        await Assert.That(adoptedBag[0]).IsEqualTo("x");
    }

    [Test]
    public async Task ReadOnlyLoaderThrowsNotSupportedBeforeNullCheck()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true, readOnly: true)
        {
            Next = ["a"],
        };
        var bag = PersistentElementBag<string>.Hydrated(owner, loader);

        await Assert.That(() => bag.Add(null!)).Throws<NotSupportedException>();
        await Assert.That(() => bag.Insert(0, null!)).Throws<NotSupportedException>();
        await Assert.That(() => bag[0] = null!).Throws<NotSupportedException>();
        await Assert.That(() => bag.Remove("a")).Throws<NotSupportedException>();
        await Assert.That(() => bag.RemoveAt(0)).Throws<NotSupportedException>();
        await Assert.That(() => bag.Clear()).Throws<NotSupportedException>();
        await Assert.That(loader.Loads).IsEqualTo(0);
    }

    [Test]
    public async Task ClearOnUnloadedNonEmptyBagLoadsFirstAndMarksModified()
    {
        var owner = new object();
        var loader = new FakeLoader(typeof(object), "_tags", optimisticLock: true)
        {
            Next = ["x", "y"],
        };
        var bag = PersistentElementBag<string>.Hydrated(owner, loader);

        bag.Clear();

        await Assert.That(loader.Loads).IsEqualTo(1);
        await Assert.That(bag.Count).IsEqualTo(0);
        await Assert.That(bag.StoredRows).IsEqualTo(StoredRowsState.NonEmpty);
        await Assert.That(bag.Modified).IsTrue();
    }

    private sealed class FakeLoader(
        Type ownerType,
        string collection,
        bool optimisticLock,
        bool readOnly = false
    ) : ElementCollectionLoader<string>(ownerType, collection, optimisticLock, readOnly)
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
