using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

/// <summary>The state a persistent bag keeps when another session's bag is handed to the session that adds its owner (ADR-0009, Decision 3).</summary>
public sealed class PersistentBagTests
{
    private sealed class Owner;

    private sealed class Member;

    /// <summary>A loader of a session that never loads: the bags of the test hold their members.</summary>
    private sealed class IdleLoader(Cascade cascade)
        : CollectionLoader<Member>(typeof(Owner), "_members", cascade, optimisticLock: true)
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<Member> Load(object owner) =>
            throw new InvalidOperationException("The bag holds its members.");

        internal override ValueTask<List<Member>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The bag holds its members.");
    }

    [Test]
    public async Task TheBagOfAnotherSessionIsModifiedAndLosesItsSnapshotWhenTheOwnerIsAdded()
    {
        var owner = new Owner();
        var member = new Member();
        var other = new IdleLoader(Cascade.DeleteOrphans);
        var added = new IdleLoader(Cascade.DeleteOrphans);
        var bag = new PersistentBag<Member>(
            owner,
            other,
            new List<Member> { member },
            modified: false
        );

        ((IPersistentCollection)bag).Accepted();

        IList<Member> field = bag;
        var adopted = PersistentBag<Member>.AdoptAdded(ref field, owner, added);

        await Assert.That(bag.Snapshot().Length).IsEqualTo(1);
        await Assert.That(adopted).IsNotSameReferenceAs(bag);
        await Assert.That(adopted.Modified).IsTrue();
        await Assert.That(adopted.Snapshot().IsEmpty).IsTrue();
        await Assert.That(adopted.Members).Contains(member);
    }

    [Test]
    public async Task ADetachedUninitializedBagThrowsWhenReadOrAddedToAndLoadsNothing()
    {
        var owner = new Owner();
        var bag = new PersistentBag<Member>(
            owner,
            new IdleLoader(Cascade.All),
            items: null,
            modified: false
        );

        bag.Detach();

        var refusal = await Assert.That(() => bag.Count).Throws<LazyInitializationException>();

        await Assert.That(() => bag.Add(new Member())).Throws<LazyInitializationException>();
        await Assert
            .That(async () => await ((IPersistentCollection)bag).InitializeAsync(default))
            .Throws<LazyInitializationException>();

        await Assert.That(refusal!.Message).Contains("evicted");
        await Assert.That(refusal.Collection).IsEqualTo("_members");
        await Assert.That(bag.IsInitialized).IsFalse();
        await Assert.That(bag.Members).IsNull();
    }

    [Test]
    public async Task ADetachedInitializedBagKeepsItsMembersAsAnOrdinaryList()
    {
        var member = new Member();
        var bag = new PersistentBag<Member>(
            new Owner(),
            new IdleLoader(Cascade.All),
            new List<Member> { member },
            modified: false
        );

        bag.Detach();
        bag.Add(new Member());

        await Assert.That(bag.Count).IsEqualTo(2);
        await Assert.That(bag[0]).IsSameReferenceAs(member);
        await Assert.That(bag.IsDetached).IsTrue();
    }

    [Test]
    public async Task ADetachedBagOfTheSessionIsReplacedWhenItsOwnerIsAddedAgain()
    {
        var owner = new Owner();
        var member = new Member();
        var loader = new IdleLoader(Cascade.All);
        var bag = new PersistentBag<Member>(
            owner,
            loader,
            new List<Member> { member },
            modified: false
        );

        bag.Detach();

        IList<Member> field = bag;
        var adopted = PersistentBag<Member>.AdoptAdded(ref field, owner, loader);

        await Assert.That(adopted).IsNotSameReferenceAs(bag);
        await Assert.That(field).IsSameReferenceAs(adopted);
        await Assert.That(adopted.IsDetached).IsFalse();
        await Assert.That(adopted.Members).Contains(member);
    }
}
