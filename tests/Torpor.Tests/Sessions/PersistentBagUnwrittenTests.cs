using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The unwritten members of a bag (ADR-0032, Decision 5), through the bag alone: members whose type
/// compares by value, and a collection that deletes its orphans without persisting its members,
/// which a session test would need a graph of its own for.
/// </summary>
public sealed class PersistentBagUnwrittenTests
{
    private sealed class Owner;

    /// <summary>A member that compares by its identifier, as an entity may override <c>Equals</c>.</summary>
    private sealed class Member(int id) : IEquatable<Member>
    {
        public int Id => id;

        public bool Equals(Member? other) => other is not null && other.Id == Id;

        public override bool Equals(object? obj) => Equals(obj as Member);

        public override int GetHashCode() => Id;
    }

    /// <summary>A loader whose session tracks the members a test says it does, and no other.</summary>
    private sealed class StandingLoader(Cascade cascade)
        : CollectionLoader<Member>(typeof(Owner), "_members", cascade, optimisticLock: true)
    {
        private readonly Dictionary<Member, EntityStanding> _standings = new(
            ReferenceEqualityComparer.Instance
        );

        public void Track(Member member, EntityStanding standing) => _standings[member] = standing;

        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        // The standing a session gives the member.
        internal override EntityStanding StandingOf(Member member) =>
            _standings.GetValueOrDefault(member, EntityStanding.Untracked);

        internal override List<Member> Load(object owner) =>
            throw new InvalidOperationException("The bag holds its members.");

        internal override ValueTask<List<Member>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The bag holds its members.");
    }

    [Test]
    public async Task RemovingAnEqualMemberTakesTheInstanceThatLeftAsTheRemovedOne()
    {
        var loaded = new Member(10);
        var unwritten = new Member(10);
        var loader = new StandingLoader(Cascade.All | Cascade.DeleteOrphans);

        loader.Track(loaded, EntityStanding.Loaded);

        var bag = new PersistentBag<Member>(
            new Owner(),
            loader,
            new List<Member> { loaded, unwritten },
            modified: true
        );

        bag.Rebaseline();

        // List.Remove finds the first member that equals the argument: the loaded one leaves.
        bag.Remove(unwritten);

        // The member with a row left, so the membership changed and its row is an orphan.
        await Assert.That(bag.Modified).IsTrue();
        await Assert.That(bag.Snapshot().ToArray()).Contains(loaded);
        await Assert.That(bag.IsUnwritten(unwritten)).IsTrue();
    }

    [Test]
    public async Task RemovingAnEqualMemberLeavesTheBaselineOfTheUnwrittenMemberThatWentAndNotOfTheArgument()
    {
        var unwritten = new Member(20);
        var equal = new Member(20);
        var bag = new PersistentBag<Member>(
            new Owner(),
            new StandingLoader(Cascade.All | Cascade.DeleteOrphans),
            new List<Member> { unwritten },
            modified: true
        );

        bag.Rebaseline();
        bag.Remove(equal);

        // The unwritten member went and no row held it: no change, and adding it again is one.
        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.IsUnwritten(unwritten)).IsFalse();
    }

    [Test]
    public async Task ABagThatHeldAnUnwrittenMemberTreatsALaterUntrackedMemberAsAnOrdinaryOne()
    {
        var unwritten = new Member(20);
        var later = new Member(21);
        var loader = new StandingLoader(Cascade.DeleteOrphans);
        var bag = new PersistentBag<Member>(
            new Owner(),
            loader,
            new List<Member> { unwritten },
            modified: true
        );

        bag.Rebaseline();
        bag.Remove(unwritten);

        // Added while writable to a collection that persists nothing, so the session never tracks it.
        bag.Add(later);
        ((IPersistentCollection)bag).Accepted();
        bag.Remove(later);

        // No unwritten member is left, so the removal is a change of the membership as any other.
        await Assert.That(bag.IsUnwritten(later)).IsFalse();
        await Assert.That(bag.Modified).IsTrue();
    }

    [Test]
    public async Task AnUnwrittenMemberTheSessionInsertedChangesTheMembershipWhenOneOccurrenceLeaves()
    {
        var written = new Member(20);
        var loader = new StandingLoader(Cascade.All | Cascade.DeleteOrphans);
        var bag = new PersistentBag<Member>(
            new Owner(),
            loader,
            new List<Member> { written, written },
            modified: true
        );

        bag.Rebaseline();

        // A flush that did not visit the bag inserted it since.
        loader.Track(written, EntityStanding.Loaded);
        bag.Remove(written);

        // It has a row: one occurrence fewer is a change, as for an ordinary member held twice.
        await Assert.That(bag.Modified).IsTrue();
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.DeleteOrphans)]
    public async Task AcceptedDropsTrackedMembersFromAnUnloadedQueueWithoutPersistWhileKeepingUntrackedOnes(
        Cascade cascade
    )
    {
        var firstUntracked = new Member(1);
        var inserted = new Member(2);
        var secondUntracked = new Member(3);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(firstUntracked);
        bag.Add(inserted);
        bag.Add(inserted);
        bag.Add(secondUntracked);
        loader.Track(inserted, EntityStanding.Loaded);

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.IsInitialized).IsFalse();
        await Assert.That(bag.HasQueued).IsTrue();
        await Assert.That(bag.Members).IsNotNull();
        await Assert.That(bag.Members!).Count().IsEqualTo(2);
        await Assert.That(bag.Members[0]).IsSameReferenceAs(firstUntracked);
        await Assert.That(bag.Members[1]).IsSameReferenceAs(secondUntracked);

        loader.Track(firstUntracked, EntityStanding.Loaded);
        loader.Track(secondUntracked, EntityStanding.Loaded);

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(bag.HasQueued).IsFalse();
        await Assert.That(bag.Members).IsNull();
    }

    [Test]
    public async Task FillLoadedDropsTheQueueOnceTheCollectionLoads()
    {
        var queued = new Member(1);
        var loader = new StandingLoader(Cascade.None);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(queued);
        await Assert.That(bag.HasQueued).IsTrue();

        bag.FillLoaded([]);

        await Assert.That(bag.IsInitialized).IsTrue();
        await Assert.That(bag.HasQueued).IsFalse();
        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(queued);

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(bag.HasQueued).IsFalse();
        await Assert.That(bag.Members).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(Cascade.DeleteOrphans)]
    [Arguments(Cascade.None)]
    public async Task AcceptedKeepsUntrackedQueuedMembersAndDropsRemovedOnesWithoutPersist(
        Cascade cascade
    )
    {
        var untracked = new Member(1);
        var removed = new Member(2);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(untracked);
        bag.Add(removed);
        loader.Track(removed, EntityStanding.Removed);

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(bag.HasQueued).IsTrue();

        bag.FillLoaded([]);

        await Assert.That(bag.Members).Count().IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(untracked);
    }

    [Test]
    [Arguments(Cascade.All)]
    [Arguments(Cascade.Persist)]
    public async Task AcceptedWithPersistDropsEvictedUntrackedMembersFromQueue(Cascade cascade)
    {
        var evicted = new Member(1);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(evicted);

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(bag.HasQueued).IsFalse();

        bag.FillLoaded([]);

        await Assert.That(bag.Members).IsEmpty();
    }
}
