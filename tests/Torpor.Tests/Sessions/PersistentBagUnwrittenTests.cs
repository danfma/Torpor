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

        private readonly QueuedRowRegistry _registry = new();

        public int TrackedBagCount => _registry.Count;

        public void Track(Member member, EntityStanding standing) => _standings[member] = standing;

        public void Evict(Member member)
        {
            _standings[member] = EntityStanding.Untracked;
            _registry.RemoveEvicted(member);
        }

        internal override void TrackQueuedWithRow(IQueuedRowBag<Member> bag) =>
            _registry.Track(bag);

        internal override void UntrackQueuedWithRow(IQueuedRowBag<Member> bag) =>
            _registry.Untrack(bag);

        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        // The standing a session gives the member.
        internal override EntityStanding StandingOf(Member member) =>
            member is null
                ? throw new InvalidOperationException("StandingOf must never be called with null.")
                : _standings.GetValueOrDefault(member, EntityStanding.Untracked);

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

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.DeleteOrphans)]
    public async Task EvictingAQueuedMemberWithARowWithoutPersistDropsItOnLoadAndFlush(
        Cascade cascade
    )
    {
        var loaded = new Member(1);
        var fresh = new Member(1);
        var loadLoader = new StandingLoader(cascade);

        var loadBag = new PersistentBag<Member>(
            new Owner(),
            loadLoader,
            items: null,
            modified: false
        );

        loadLoader.Track(loaded, EntityStanding.Loaded);
        loadBag.Add(loaded);
        loadLoader.Evict(loaded);

        await Assert.That(loadBag.Modified).IsFalse();
        await Assert.That(loadLoader.TrackedBagCount).IsEqualTo(0);

        loadBag.FillLoaded([fresh]);

        await Assert.That(loadBag.Modified).IsFalse();
        await Assert.That(loadBag.Count).IsEqualTo(1);
        await Assert.That(loadBag[0]).IsSameReferenceAs(fresh);

        var flushLoader = new StandingLoader(cascade);

        var flushBag = new PersistentBag<Member>(
            new Owner(),
            flushLoader,
            items: null,
            modified: false
        );

        flushLoader.Track(loaded, EntityStanding.Loaded);
        flushBag.Add(loaded);
        flushLoader.Evict(loaded);

        ((IPersistentCollection)flushBag).Accepted();

        await Assert.That(flushBag.Modified).IsFalse();
        await Assert.That(flushBag.HasQueued).IsFalse();
        await Assert.That(flushLoader.TrackedBagCount).IsEqualTo(0);

        flushBag.FillLoaded([fresh]);

        await Assert.That(flushBag.Count).IsEqualTo(1);
        await Assert.That(flushBag[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    [Arguments(Cascade.Persist)]
    [Arguments(Cascade.All)]
    public async Task EvictingAQueuedMemberWithARowWithPersistMakesBagCleanAndDropsItOnLoad(
        Cascade cascade
    )
    {
        var loaded = new Member(1);
        var fresh = new Member(1);
        var added = new Member(2);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);
        loader.Evict(loaded);

        await Assert.That(bag.Modified).IsFalse();

        bag.FillLoaded([fresh]);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(fresh);

        var secondLoader = new StandingLoader(cascade);

        var secondBag = new PersistentBag<Member>(
            new Owner(),
            secondLoader,
            items: null,
            modified: false
        );

        secondLoader.Track(loaded, EntityStanding.Loaded);
        secondBag.Add(loaded);
        secondLoader.Evict(loaded);
        secondBag.Add(added);

        await Assert.That(secondBag.Modified).IsTrue();

        secondBag.FillLoaded([fresh]);

        await Assert.That(secondBag.Count).IsEqualTo(2);
        await Assert.That(secondBag[0]).IsSameReferenceAs(fresh);
        await Assert.That(secondBag[1]).IsSameReferenceAs(added);
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.All)]
    public async Task EvictingARepeatedQueuedMemberWithARowDropsEveryOccurrence(Cascade cascade)
    {
        var loaded = new Member(1);
        var fresh = new Member(1);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);
        bag.Add(loaded);
        loader.Evict(loaded);

        await Assert.That(bag.Modified).IsFalse();

        bag.FillLoaded([fresh]);

        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.All)]
    public async Task ExplicitlyReAddingAnEvictedQueuedMemberWithARowTreatsItAsUntracked(
        Cascade cascade
    )
    {
        var loaded = new Member(1);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);
        bag.Add(loaded);
        loader.Evict(loaded);

        await Assert.That(bag.Modified).IsFalse();

        bag.Add(loaded);

        await Assert.That(bag.Modified).IsTrue();

        bag.FillLoaded([]);

        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(loaded);
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.All)]
    public async Task EvictingAQueuedRemovedMemberDropsItAsWell(Cascade cascade)
    {
        var removed = new Member(1);
        var fresh = new Member(1);
        var loader = new StandingLoader(cascade);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(removed, EntityStanding.Removed);
        bag.Add(removed);
        loader.Evict(removed);

        await Assert.That(bag.Modified).IsFalse();

        bag.FillLoaded([fresh]);

        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    public async Task RebaselineRecordsQueuedMemberWithARowSoEvictingItStaysClean()
    {
        var member = new Member(1);
        var fresh = new Member(1);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(member, EntityStanding.New);
        bag.Add(member);
        loader.Track(member, EntityStanding.Loaded);
        bag.Rebaseline();
        loader.Evict(member);

        await Assert.That(bag.Modified).IsFalse();

        bag.FillLoaded([fresh]);

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    public async Task EvictingALoadedMemberBeforeRebaselineLeavesNoUnwrittenMemberAndAllowsExplicitReAdd()
    {
        var loaded = new Member(1);
        var fresh = new Member(1);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);
        loader.Evict(loaded);
        bag.Rebaseline();

        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.HoldsUnwritten).IsFalse();

        ((IPersistentCollection)bag).Accepted();
        bag.FillLoaded([fresh]);

        await Assert.That(bag.Count).IsEqualTo(1);
        await Assert.That(bag[0]).IsSameReferenceAs(fresh);

        var reAddedLoader = new StandingLoader(Cascade.All);

        var reAddedBag = new PersistentBag<Member>(
            new Owner(),
            reAddedLoader,
            items: null,
            modified: false
        );

        reAddedLoader.Track(loaded, EntityStanding.Loaded);
        reAddedBag.Add(loaded);
        reAddedLoader.Evict(loaded);
        reAddedBag.Rebaseline();
        reAddedBag.Add(loaded);

        await Assert.That(reAddedBag.Modified).IsTrue();

        reAddedBag.FillLoaded([]);

        await Assert.That(reAddedBag.Count).IsEqualTo(1);
        await Assert.That(reAddedBag[0]).IsSameReferenceAs(loaded);
    }

    [Test]
    public async Task EvictingALoadedMemberKeepsBagModifiedWhenADuplicateOfAnUnwrittenMemberWasAddedAfterBaseline()
    {
        var unwritten = new Member(1);
        var loaded = new Member(2);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(unwritten);
        bag.Rebaseline();
        bag.Add(unwritten);
        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);
        loader.Evict(loaded);

        await Assert.That(bag.Modified).IsTrue();
    }

    [Test]
    public async Task DetachingWithAQueuedRowMemberUntracksTheBag()
    {
        var loaded = new Member(1);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(loaded, EntityStanding.Loaded);
        bag.Add(loaded);

        await Assert.That(loader.TrackedBagCount).IsEqualTo(1);

        bag.Detach();

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(bag.IsDetached).IsTrue();
    }

    [Test]
    public async Task AcceptedAndFillLoadedUntrackBagsHoldingQueuedRowMembers()
    {
        var loaded = new Member(1);
        var acceptLoader = new StandingLoader(Cascade.All);

        var acceptBag = new PersistentBag<Member>(
            new Owner(),
            acceptLoader,
            items: null,
            modified: false
        );

        acceptLoader.Track(loaded, EntityStanding.Loaded);
        acceptBag.Add(loaded);

        await Assert.That(acceptLoader.TrackedBagCount).IsEqualTo(1);

        ((IPersistentCollection)acceptBag).Accepted();

        await Assert.That(acceptLoader.TrackedBagCount).IsEqualTo(0);

        var fillLoader = new StandingLoader(Cascade.All);

        var fillBag = new PersistentBag<Member>(
            new Owner(),
            fillLoader,
            items: null,
            modified: false
        );

        fillLoader.Track(loaded, EntityStanding.Loaded);
        fillBag.Add(loaded);

        await Assert.That(fillLoader.TrackedBagCount).IsEqualTo(1);

        fillBag.FillLoaded([]);

        await Assert.That(fillLoader.TrackedBagCount).IsEqualTo(0);
    }

    [Test]
    public async Task RebaselineClearingLastWithRowUntracksBag()
    {
        var member = new Member(1);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(member, EntityStanding.Loaded);
        bag.Add(member);

        await Assert.That(loader.TrackedBagCount).IsEqualTo(1);

        loader.Track(member, EntityStanding.Untracked);
        bag.Rebaseline();

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
    }

    [Test]
    public async Task AdoptUnseenPreservesDomainMembersAcrossEvictionAndCancelDelete()
    {
        var loaded = new Member(1);
        var owner = new Owner();
        var loader = new StandingLoader(Cascade.All);
        IList<Member> field = new List<Member> { loaded };

        loader.Track(loaded, EntityStanding.Loaded);

        var bag = PersistentBag<Member>.AdoptUnseen(ref field, owner, loader);

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);

        loader.Evict(loaded);

        var added = PersistentBag<Member>.AdoptAdded(ref field, owner, loader);

        await Assert.That(added).IsSameReferenceAs(bag);
        await Assert.That(added.IsInitialized).IsTrue();
        await Assert.That(added.Count).IsEqualTo(1);
        await Assert.That(added[0]).IsSameReferenceAs(loaded);
    }

    [Test]
    public async Task ReboundRecomputesWithRowAndRegistersOnTargetLoader()
    {
        var loaded = new Member(1);
        var fresh = new Member(1);
        var owner = new Owner();
        var firstLoader = new StandingLoader(Cascade.Persist);
        var secondLoader = new StandingLoader(Cascade.Persist);

        var original = new PersistentBag<Member>(owner, firstLoader, items: null, modified: false);

        original.Add(loaded);

        await Assert.That(firstLoader.TrackedBagCount).IsEqualTo(0);

        IList<Member> field = original;

        secondLoader.Track(loaded, EntityStanding.Loaded);

        var rebound = PersistentBag<Member>.AdoptAdded(ref field, owner, secondLoader);

        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(1);
        await Assert.That(rebound.Modified).IsTrue();

        secondLoader.Evict(loaded);

        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(rebound.Modified).IsFalse();

        rebound.FillLoaded([fresh]);

        await Assert.That(rebound.Count).IsEqualTo(1);
        await Assert.That(rebound[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    public async Task QueueingNullOnAnUnloadedBagDoesNotThrowWhenEvaluatingStandings()
    {
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(null!);
        bag.Rebaseline();

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(bag.Modified).IsFalse();
    }

    [Test]
    public async Task AdoptAddedOnDomainHeldBagUntracksQueuedWithRowMember()
    {
        var loaded = new Member(1);
        var owner = new Owner();
        var loader = new StandingLoader(Cascade.All);
        IList<Member> field = new List<Member>();

        loader.Track(loaded, EntityStanding.Loaded);

        var unseen = PersistentBag<Member>.AdoptUnseen(ref field, owner, loader);

        unseen.Add(loaded);

        await Assert.That(loader.TrackedBagCount).IsEqualTo(1);

        var added = PersistentBag<Member>.AdoptAdded(ref field, owner, loader);

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(added.IsInitialized).IsTrue();
        await Assert.That(added.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ReboundPreservesPerEntryPostBaselineFlagWhenForcedFlagIsFalse()
    {
        var unwritten = new Member(1);
        var loadedInSecond = new Member(2);
        var owner = new Owner();
        var firstLoader = new StandingLoader(Cascade.Persist);
        var secondLoader = new StandingLoader(Cascade.Persist);

        var original = new PersistentBag<Member>(owner, firstLoader, items: null, modified: false);

        original.Add(unwritten);
        original.Rebaseline();
        original.Add(loadedInSecond);

        IList<Member> field = original;

        secondLoader.Track(loadedInSecond, EntityStanding.Loaded);

        var rebound = PersistentBag<Member>.Adopt(ref field, owner, secondLoader);

        await Assert.That(rebound.Modified).IsTrue();
        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(1);

        secondLoader.Evict(loadedInSecond);

        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(rebound.Modified).IsFalse();
    }

    [Test]
    public async Task ReboundDropsNewlyWithRowMemberFromSnapshotAndUnwrittenCount()
    {
        var promoted = new Member(1);
        var fresh = new Member(1);
        var owner = new Owner();
        var firstLoader = new StandingLoader(Cascade.Persist);
        var secondLoader = new StandingLoader(Cascade.Persist);

        var original = new PersistentBag<Member>(owner, firstLoader, items: null, modified: false);

        original.Add(promoted);
        original.Rebaseline();

        await Assert.That(original.HoldsUnwritten).IsTrue();
        await Assert.That(original.IsUnwritten(promoted)).IsTrue();

        IList<Member> field = original;

        secondLoader.Track(promoted, EntityStanding.Loaded);

        var rebound = PersistentBag<Member>.Adopt(ref field, owner, secondLoader);

        await Assert.That(rebound.HoldsUnwritten).IsFalse();
        await Assert.That(rebound.IsUnwritten(promoted)).IsFalse();
        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(1);

        secondLoader.Evict(promoted);
        ((IPersistentCollection)rebound).Accepted();
        rebound.FillLoaded([fresh]);

        await Assert.That(secondLoader.TrackedBagCount).IsEqualTo(0);
        await Assert.That(rebound.Count).IsEqualTo(1);
        await Assert.That(rebound[0]).IsSameReferenceAs(fresh);
    }

    [Test]
    public async Task QueueingNullOnAnUnloadedBagWithoutCascadePersistDropsNullOnAccepted()
    {
        var loader = new StandingLoader(Cascade.None);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        bag.Add(null!);

        ((IPersistentCollection)bag).Accepted();
        bag.FillLoaded([]);

        await Assert.That(bag).IsEmpty();
        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
    }

    [Test]
    public async Task RebaselineOnADetachedBagDoesNotRegisterItInQueuedRowRegistry()
    {
        var member = new Member(1);
        var loader = new StandingLoader(Cascade.All);
        var bag = new PersistentBag<Member>(new Owner(), loader, items: null, modified: false);

        loader.Track(member, EntityStanding.Loaded);
        bag.Add(member);
        bag.Detach();

        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);

        bag.Rebaseline();

        await Assert.That(bag.IsDetached).IsTrue();
        await Assert.That(loader.TrackedBagCount).IsEqualTo(0);
    }
}
