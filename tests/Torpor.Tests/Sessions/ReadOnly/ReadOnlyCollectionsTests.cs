using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The collections of a read-only owner (ADR-0032, Decision 4): they load as a writable owner's do,
/// a membership change is refused at the flush and dirty for <c>IsDirty()</c>, a writable
/// member's own change is written, and a promotion takes a change made while the owner was
/// read-only as the baseline (Decision 5).
/// </summary>
public sealed class ReadOnlyCollectionsTests
{
    private const string Refusal =
        "make the owner writable first (ISession.SetReadOnly(owner, false)";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABagOfAnotherOwnerHeldByAReadOnlyOwnerIsRefusedAsShared(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var owner = (await session.Get<Folio, int>(api, 1))!;

        session.DefaultReadOnly = true;

        var holder = (await session.Get<Folio, int>(api, 2))!;

        holder.ShareLeavesOf(owner);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("a list must not be shared by two owners");
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberRemovedFromTheCollectionOfAReadOnlyOwnerIsRefusedAtTheFlush(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1).WithLeaf(11, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        await session.Initialize(api, folio!.Leaves);
        folio.Remove(folio.Leaves.First());

        await Assert.That(session.IsDirty()).IsTrue();
        var refusal = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert
            .That(refusal!.Message)
            .Contains("of the read-only 'Torpor.Tests.Sessions.ReadOnly.Folio' with identifier '1'")
            .And.Contains(Refusal);
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberAddedToTheUnreadCollectionOfAReadOnlyOwnerIsRefusedAtTheFlush(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        folio!.Add(new Leaf(20, "queued"));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Refusal);
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnchangedCollectionOfAReadOnlyOwnerIsLoadedAndNeitherRefusedNorWritten(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        await session.Initialize(api, folio!.Leaves);

        await Assert.That(folio.Leaves.Single().Id).IsEqualTo(10);
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWritableMemberOfAReadOnlyOwnerHasItsOwnChangeWritten(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var folio = await session.Get<Folio, int>(api, 1);

        await session.Initialize(api, folio!.Leaves);
        session.SetReadOnly(folio, true);
        folio.Title = "not written";
        folio.Leaves.Single().Text = "written";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("UPDATE", "folios")).IsEmpty();
        await Assert.That(session.IsReadOnly(folio.Leaves.Single())).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerMadeReadOnlyAfterItsGuardFailedIsGivenNoVersionOnlyUpdate(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1).WithLeaf(11, 1);
        await using var session = world.Factory.OpenSession();
        var folio = (await session.Get<Folio, int>(api, 1))!;

        await session.Initialize(api, folio.Leaves);
        folio.Remove(folio.Leaves.Single(leaf => leaf.Id == 10));

        // The guard's version-only update finds no row: the flush fails after marking it.
        world.Affected = 0;

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        world.Affected = 1;
        world.Writes.Clear();
        session.SetReadOnly(folio, true);
        session.SetReadOnly(folio, false);

        await session.Flush(api);

        // The failed flush's cascade had marked the orphan for deletion, and that delete stands; the
        // promotion took the membership as its baseline, so the owner's version is not written.
        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("UPDATE", "folios")).IsEmpty();
    }

    /// <summary>How a test makes its read-only owner writable.</summary>
    public enum Promotion
    {
        /// <summary>A writable <c>Get</c> that meets it.</summary>
        Get,

        /// <summary><c>SetReadOnly(owner, false)</c>.</summary>
        SetReadOnly,
    }

    [Test]
    [Arguments(SessionApi.Sync, Promotion.Get)]
    [Arguments(SessionApi.Async, Promotion.Get)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly)]
    public async Task AMemberRemovedWhileTheOwnerWasReadOnlyIsNotDeletedAfterAPromotion(
        SessionApi api,
        Promotion promotion
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1).WithLeaf(11, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = (await session.Get<Folio, int>(api, 1))!;

        await session.Initialize(api, folio.Leaves);
        folio.Remove(folio.Leaves.Single(leaf => leaf.Id == 10));
        await Promote(session, api, promotion, folio);

        await Assert.That(session.IsReadOnly(folio)).IsFalse();
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        // A change made once the owner is writable is compared with the membership it was promoted with.
        folio.Remove(folio.Leaves.Single());
        await session.Flush(api);

        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(11)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(10)");
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    /// <summary>Whether a test's bag is read before the change made while its owner is read-only.</summary>
    public enum BagState
    {
        /// <summary>Never read: an addition is queued.</summary>
        Unloaded,

        /// <summary>Read through <c>Initialize</c>: an addition joins its members.</summary>
        Loaded,
    }

    [Test]
    [Arguments(SessionApi.Sync, Promotion.Get, BagState.Unloaded)]
    [Arguments(SessionApi.Async, Promotion.Get, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly, BagState.Unloaded)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, Promotion.Get, BagState.Loaded)]
    [Arguments(SessionApi.Async, Promotion.Get, BagState.Loaded)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly, BagState.Loaded)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly, BagState.Loaded)]
    public async Task AMemberAddedWhileTheOwnerWasReadOnlyIsNotWrittenAfterAPromotion(
        SessionApi api,
        Promotion promotion,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var folio = await ReadOnlyFolio(session, api, bag);

        folio.Add(new Leaf(20, "added while read-only"));
        await Promote(session, api, promotion, folio);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        // A change made once the owner is writable writes itself, and only itself.
        folio.Add(new Leaf(21, "added once writable"));
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(folio.Leaves.Select(leaf => leaf.Id)).Contains(20);
    }

    [Test]
    [Arguments(SessionApi.Sync, Promotion.Get, BagState.Unloaded)]
    [Arguments(SessionApi.Async, Promotion.Get, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly, BagState.Unloaded)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, Promotion.Get, BagState.Loaded)]
    [Arguments(SessionApi.Async, Promotion.Get, BagState.Loaded)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly, BagState.Loaded)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly, BagState.Loaded)]
    public async Task AMemberAddedWhileTheOwnerWasReadOnlyAndRemovedAfterAPromotionWritesNothing(
        SessionApi api,
        Promotion promotion,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var folio = await ReadOnlyFolio(session, api, bag);
        var added = new Leaf(20, "added while read-only");

        folio.Add(added);
        await Promote(session, api, promotion, folio);
        folio.Remove(added);

        // The member never had a row, so removing it changes no membership the database holds:
        // neither its delete nor the owner's version-only update is sent.
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        // Added again once the owner is writable, it is a change of its own, and written.
        folio.Add(added);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberSetOverItselfByIndexStaysUnwritten(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);
        var leaves = (IList<Leaf>)folio.Leaves;
        var index = leaves.IndexOf(unwritten);

        leaves[index] = leaves[index];
        folio.Add(new Leaf(21, "added once writable"));
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberReplacedWhileItSitsAtAnotherIndexStaysUnwritten(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);
        var leaves = (IList<Leaf>)folio.Leaves;

        await session.Initialize(api, folio.Leaves);
        folio.Add(unwritten);
        leaves[leaves.IndexOf(unwritten)] = PlacedIn(folio, 21);
        await session.Flush(api);

        await Assert.That(leaves.Count(leaf => ReferenceEquals(leaf, unwritten))).IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberReplacedByIndexLeavesTheBaselineAndIsWrittenWhenAddedAgain(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);
        var leaves = (IList<Leaf>)folio.Leaves;

        leaves[leaves.IndexOf(unwritten)] = PlacedIn(folio, 21);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");

        // It has no row, so it left the baseline: added again it is a change of its own.
        folio.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(2);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(20)");
    }

    /// <summary>How a test takes one occurrence of an instance out of its bag.</summary>
    public enum Removal
    {
        /// <summary><c>Remove(item)</c>.</summary>
        Remove,

        /// <summary><c>RemoveAt(index)</c>.</summary>
        RemoveAt,
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded, Removal.Remove)]
    [Arguments(SessionApi.Async, BagState.Unloaded, Removal.Remove)]
    [Arguments(SessionApi.Sync, BagState.Loaded, Removal.Remove)]
    [Arguments(SessionApi.Async, BagState.Loaded, Removal.Remove)]
    [Arguments(SessionApi.Sync, BagState.Unloaded, Removal.RemoveAt)]
    [Arguments(SessionApi.Async, BagState.Unloaded, Removal.RemoveAt)]
    [Arguments(SessionApi.Sync, BagState.Loaded, Removal.RemoveAt)]
    [Arguments(SessionApi.Async, BagState.Loaded, Removal.RemoveAt)]
    public async Task AnUnwrittenMemberRemovedWhileItSitsAtAnotherIndexStaysUnwritten(
        SessionApi api,
        BagState bag,
        Removal removal
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);
        var leaves = (IList<Leaf>)folio.Leaves;

        await session.Initialize(api, folio.Leaves);
        folio.Add(unwritten);

        if (removal == Removal.Remove)
        {
            leaves.Remove(unwritten);
        }
        else
        {
            leaves.RemoveAt(leaves.IndexOf(unwritten));
        }

        folio.Add(new Leaf(21, "added once writable"));
        await session.Flush(api);

        await Assert.That(leaves.Count(leaf => ReferenceEquals(leaf, unwritten))).IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task ClearingABagThatHoldsAnUnwrittenMemberWritesNothingForIt(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);

        ((IList<Leaf>)folio.Leaves).Clear();
        await session.Flush(api);

        // The loaded member is an orphan whose row goes; the unwritten one has none.
        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "leaves")).IsEmpty();
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);

        // Added again, it is a change of its own.
        folio.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task ClearingABagThatHoldsAnUnwrittenMemberTwiceChangesNothingToWrite(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten, unwritten);

        ((IList<Leaf>)folio.Leaves).Clear();

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        // Neither occurrence is left in the baseline: added again, the member is written.
        folio.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberTheApplicationAddsToTheSessionIsInsertedLinkedToItsOwner(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);

        session.Add(unwritten);
        await session.Flush(api);

        // The key of the row comes from the member's own reference, set by Folio.Add.
        await Assert.That(world.Writes).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert
            .That(world.Binder.Calls.TakeLast(3))
            .IsEquivalentTo(
                ["Add<Int32>(20)", "Add<String>(added while read-only)", "Add<Int32>(1)"],
                CollectionOrdering.Matching
            );

        // The row exists and holds the owner's key now, so removing the member is a change of the
        // membership the database holds: the owner's version and the orphan's row.
        world.WithLeaf(20, 1, "added while read-only");
        world.Writes.Clear();
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(20)");
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberTheApplicationAddsToTheSessionOfAnOwnerWithoutVersionOrOrphanDeletes(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithCrate(1, "one").WithParcel(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var crate = (await session.Get<Crate, int>(api, 1))!;

        if (bag == BagState.Loaded)
        {
            await session.Initialize(api, crate.Parcels);
        }

        var unwritten = new Parcel(20, "added while read-only");

        crate.Add(unwritten);
        session.SetReadOnly(crate, false);
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        session.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.Writes).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "parcels")).Count().IsEqualTo(1);

        // Neither a version to bump nor an orphan to delete: the row stays, as an ordinary member's.
        world.Writes.Clear();
        ((IList<Parcel>)crate.Parcels).Remove(unwritten);
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
    }

    /// <summary>How a test orders the removal of a member from its bag and its addition to the session.</summary>
    public enum SessionAddOrder
    {
        /// <summary><c>session.Add(member)</c>, then the removal from the bag.</summary>
        AddThenRemove,

        /// <summary>The removal from the bag, then <c>session.Add(member)</c>.</summary>
        RemoveThenAdd,
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded, SessionAddOrder.AddThenRemove)]
    [Arguments(SessionApi.Async, BagState.Unloaded, SessionAddOrder.AddThenRemove)]
    [Arguments(SessionApi.Sync, BagState.Loaded, SessionAddOrder.AddThenRemove)]
    [Arguments(SessionApi.Async, BagState.Loaded, SessionAddOrder.AddThenRemove)]
    [Arguments(SessionApi.Sync, BagState.Unloaded, SessionAddOrder.RemoveThenAdd)]
    [Arguments(SessionApi.Async, BagState.Unloaded, SessionAddOrder.RemoveThenAdd)]
    [Arguments(SessionApi.Sync, BagState.Loaded, SessionAddOrder.RemoveThenAdd)]
    [Arguments(SessionApi.Async, BagState.Loaded, SessionAddOrder.RemoveThenAdd)]
    public async Task AnUnwrittenMemberAddedToTheSessionAndRemovedBeforeTheFlushIsInsertedWhateverTheOrder(
        SessionApi api,
        BagState bag,
        SessionAddOrder order
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);

        if (order == SessionAddOrder.AddThenRemove)
        {
            session.Add(unwritten);
            ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        }
        else
        {
            ((IList<Leaf>)folio.Leaves).Remove(unwritten);
            session.Add(unwritten);
        }

        await session.Flush(api);

        // The application asked for the insert, so it stands. The row is not linked to a membership
        // the database held, so the owner's version does not move and no orphan is deleted.
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
        await Assert.That(world.WritesTo("UPDATE", "folios")).IsEmpty();
    }

    /// <summary>What a test's bag holds, or held, beside the member it evicts.</summary>
    public enum UnwrittenState
    {
        /// <summary>No unwritten member.</summary>
        None,

        /// <summary>An unwritten member the bag still holds.</summary>
        Held,

        /// <summary>An unwritten member that was removed again: the bag holds none.</summary>
        RemovedAgain,
    }

    [Test]
    [Arguments(SessionApi.Sync, UnwrittenState.None)]
    [Arguments(SessionApi.Async, UnwrittenState.None)]
    [Arguments(SessionApi.Sync, UnwrittenState.Held)]
    [Arguments(SessionApi.Async, UnwrittenState.Held)]
    [Arguments(SessionApi.Sync, UnwrittenState.RemovedAgain)]
    [Arguments(SessionApi.Async, UnwrittenState.RemovedAgain)]
    public async Task AnEvictedMemberRemovedFromALoadedBagStillChangesTheOwnersVersion(
        SessionApi api,
        UnwrittenState state
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio =
            state == UnwrittenState.None
                ? await PromotedFolioHolding(session, world, api, BagState.Loaded)
                : await PromotedFolioHolding(session, world, api, BagState.Loaded, unwritten);
        var leaves = (IList<Leaf>)folio.Leaves;

        if (state == UnwrittenState.RemovedAgain)
        {
            leaves.Remove(unwritten);
            await session.Flush(api);
        }

        var evicted = leaves.Single(leaf => leaf.Id == 10);

        session.Evict(evicted);
        leaves.Remove(evicted);
        await session.Flush(api);

        // The evicted member has a row, whatever else the bag holds or held: its removal is a change
        // of the membership the database holds. The session no longer tracks it, so it deletes nothing.
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertedUnwrittenMemberTheSessionEvictsStillChangesTheVersionWhenRemoved(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Loaded, unwritten);

        session.Add(unwritten);
        await session.Flush(api);

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);

        // The flush wrote the member, although it left the bag unmodified: it has a row now.
        world.Writes.Clear();
        session.Evict(unwritten);
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertedUnwrittenMemberTheSessionDeletedStillChangesTheVersionWhenRemoved(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Loaded, unwritten);

        session.Add(unwritten);
        await session.Flush(api);
        session.Delete(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);

        world.Writes.Clear();
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
    }

    /// <summary>What a test does to an unwritten member the session inserted, before the bag loads.</summary>
    public enum AfterTheInsert
    {
        /// <summary><c>session.Delete(member)</c> and a flush.</summary>
        Delete,

        /// <summary><c>session.Evict(member)</c>, the row staying.</summary>
        Evict,

        /// <summary>The member moves to another owner, and a flush.</summary>
        MoveToAnotherOwner,
    }

    [Test]
    [Arguments(SessionApi.Sync, AfterTheInsert.Delete)]
    [Arguments(SessionApi.Async, AfterTheInsert.Delete)]
    [Arguments(SessionApi.Sync, AfterTheInsert.Evict)]
    [Arguments(SessionApi.Async, AfterTheInsert.Evict)]
    [Arguments(SessionApi.Sync, AfterTheInsert.MoveToAnotherOwner)]
    [Arguments(SessionApi.Async, AfterTheInsert.MoveToAnotherOwner)]
    public async Task AnInsertedUnwrittenMemberOfAnUnloadedBagIsNotQueuedAgainOnceTheSessionWroteIt(
        SessionApi api,
        AfterTheInsert change
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Unloaded, unwritten);

        session.Add(unwritten);
        await session.Flush(api);
        world.WithLeaf(20, 1, "added while read-only");

        switch (change)
        {
            case AfterTheInsert.Delete:
                session.Delete(unwritten);
                await session.Flush(api);
                world.WithoutLeaf(20);

                break;
            case AfterTheInsert.Evict:
                session.Evict(unwritten);

                break;
            default:
                unwritten.PlaceIn(new Folio(2, "two"));
                await session.Flush(api);
                world.WithLeaf(20, 2, "added while read-only");

                break;
        }

        await session.Initialize(api, folio.Leaves);

        // The row is the database's to give once the session wrote it, whatever became of the
        // instance, and a queue of the unwritten members must not give it a second time.
        var expected = change == AfterTheInsert.Evict ? 1 : 0;

        await Assert.That(folio.Leaves.Count(leaf => leaf.Id == 20)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(SessionApi.Sync, AfterTheInsert.Delete)]
    [Arguments(SessionApi.Async, AfterTheInsert.Delete)]
    [Arguments(SessionApi.Sync, AfterTheInsert.Evict)]
    [Arguments(SessionApi.Async, AfterTheInsert.Evict)]
    [Arguments(SessionApi.Sync, AfterTheInsert.MoveToAnotherOwner)]
    [Arguments(SessionApi.Async, AfterTheInsert.MoveToAnotherOwner)]
    public async Task AnUnwrittenMemberOfAnUnloadedBagOfAnOwnerMadeReadOnlyAgainIsNotQueuedAgainOnceTheSessionWroteIt(
        SessionApi api,
        AfterTheInsert change
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Unloaded, unwritten);

        session.SetReadOnly(folio, true);
        session.Add(unwritten);
        await session.Flush(api);
        world.WithLeaf(20, 1, "added while read-only");

        switch (change)
        {
            case AfterTheInsert.Delete:
                session.Delete(unwritten);
                await session.Flush(api);
                world.WithoutLeaf(20);

                break;
            case AfterTheInsert.Evict:
                session.Evict(unwritten);

                break;
            default:
                unwritten.PlaceIn(new Folio(2, "two"));
                await session.Flush(api);
                world.WithLeaf(20, 2, "added while read-only");

                break;
        }

        await session.Initialize(api, folio.Leaves);

        // The flush of the read-only owner settled the bag as any flush does: the row is the
        // database's to give once the session wrote it.
        var expected = change == AfterTheInsert.Evict ? 1 : 0;

        await Assert.That(folio.Leaves.Count(leaf => leaf.Id == 20)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertedUnwrittenMemberOfALoadedBagOfAnOwnerMadeReadOnlyAgainChangesTheVersionWhenRemoved(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Loaded, unwritten);

        session.SetReadOnly(folio, true);
        session.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);

        session.Evict(unwritten);
        session.SetReadOnly(folio, false);
        world.Writes.Clear();
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        // The flush wrote the member, so it has a row: its removal changes the membership.
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberLeavesAnOwnerMadeReadOnlyAgainCleanAndANewChangeIsStillRefused(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, bag, unwritten);

        session.SetReadOnly(folio, true);

        // Settling the bag is no change of it: nothing is refused, dirty or written.
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(world.Writes).IsEmpty();

        folio.Add(new Leaf(21, "added while read-only again"));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Refusal);
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertedUnwrittenMemberHeldTwiceChangesTheVersionWhenOneOccurrenceIsRemoved(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(
            session,
            world,
            api,
            BagState.Loaded,
            unwritten,
            unwritten
        );

        session.Add(unwritten);
        await session.Flush(api);
        world.Writes.Clear();
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        // As for an ordinary member held twice: the collection changed.
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AMemberTheSessionTrackedAsNewBeforeThePromotionIsInsertedWhateverTheBag(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var folio = await ReadOnlyFolio(session, api, bag);
        var tracked = new Leaf(20, "tracked while read-only");

        folio.Add(tracked);
        session.Add(tracked);
        session.SetReadOnly(folio, false);
        ((IList<Leaf>)folio.Leaves).Remove(tracked);
        await session.Flush(api);

        // The session writes what it tracks as new, so its insert stands; no row held the member,
        // so removing it is no change of the membership.
        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "leaves")).IsEmpty();
        await Assert.That(world.WritesTo("UPDATE", "folios")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberWithARowEvictedWhileTheOwnerWasReadOnlyStaysSeenWhenTheBagWasAlsoChanged(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var folio = await ReadOnlyFolio(session, api, BagState.Loaded);
        var evicted = folio.Leaves.Single();

        session.Evict(evicted);
        folio.Add(new Leaf(21, "added while read-only"));
        session.SetReadOnly(folio, false);
        ((IList<Leaf>)folio.Leaves).Remove(evicted);
        await session.Flush(api);

        // It has a row whatever the session tracks: removing it changes the membership.
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "leaves")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnwrittenMemberTheSessionWroteIsNotQueuedAgainByTheNextFlushOfAnUnloadedBag(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Unloaded, unwritten);

        session.Add(unwritten);
        folio.Add(new Leaf(21, "added once writable"));
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(2);

        // Written, so the member is no longer unwritten, and its deletion is not undone by a queue.
        session.Delete(unwritten);
        await session.Flush(api);
        await session.Initialize(api, folio.Leaves);

        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(folio.Leaves.Select(leaf => leaf.Id)).DoesNotContain(20);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnwrittenMemberInsertedByTheSessionAppearsOnceInTheBaselineOfALoadedBag(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Unloaded, unwritten);

        session.Add(unwritten);
        await session.Flush(api);

        // The row is in the database now: the bag loads it beside the rows it held already.
        world.WithLeaf(20, 1, "added while read-only");
        world.Writes.Clear();
        ((IList<Leaf>)folio.Leaves).Remove(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoFlushesOfAnUnloadedBagKeepItsUnwrittenMemberInTheBagAndNeverWriteIt(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Leaf(20, "added while read-only");
        var folio = await PromotedFolioHolding(session, world, api, BagState.Unloaded, unwritten);

        folio.Add(new Leaf(21, "added once writable"));
        await session.Flush(api);

        folio.Add(new Leaf(22, "added once writable, again"));
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "leaves")).Count().IsEqualTo(2);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(22)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");

        // Still queued: the bag was never read, and loading it holds the member beside the rows.
        await session.Initialize(api, folio.Leaves);

        await Assert.That(folio.Leaves.Select(leaf => leaf.Id)).Contains(10);
        await Assert.That(folio.Leaves.Select(leaf => leaf.Id)).Contains(20);
    }

    /// <summary>How a test changes a bag that holds an unwritten member twice or once.</summary>
    public enum BagOperation
    {
        /// <summary><c>bag[i] = bag[i]</c>.</summary>
        SetOverItself,

        /// <summary>Replaces one of two occurrences of the member by index.</summary>
        ReplaceOneOfTwo,

        /// <summary><c>Remove(member)</c> while the bag holds it twice.</summary>
        RemoveOneOfTwo,

        /// <summary><c>RemoveAt(index)</c> while the bag holds the member twice.</summary>
        RemoveAtOneOfTwo,
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded, BagOperation.SetOverItself)]
    [Arguments(SessionApi.Async, BagState.Unloaded, BagOperation.SetOverItself)]
    [Arguments(SessionApi.Sync, BagState.Loaded, BagOperation.SetOverItself)]
    [Arguments(SessionApi.Async, BagState.Loaded, BagOperation.SetOverItself)]
    [Arguments(SessionApi.Sync, BagState.Unloaded, BagOperation.ReplaceOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Unloaded, BagOperation.ReplaceOneOfTwo)]
    [Arguments(SessionApi.Sync, BagState.Loaded, BagOperation.ReplaceOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Loaded, BagOperation.ReplaceOneOfTwo)]
    [Arguments(SessionApi.Sync, BagState.Unloaded, BagOperation.RemoveOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Unloaded, BagOperation.RemoveOneOfTwo)]
    [Arguments(SessionApi.Sync, BagState.Loaded, BagOperation.RemoveOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Loaded, BagOperation.RemoveOneOfTwo)]
    [Arguments(SessionApi.Sync, BagState.Unloaded, BagOperation.RemoveAtOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Unloaded, BagOperation.RemoveAtOneOfTwo)]
    [Arguments(SessionApi.Sync, BagState.Loaded, BagOperation.RemoveAtOneOfTwo)]
    [Arguments(SessionApi.Async, BagState.Loaded, BagOperation.RemoveAtOneOfTwo)]
    public async Task AnUnwrittenMemberOfABagThatKeepsNoSnapshotStaysUnwrittenWhileItsInstanceIsHeld(
        SessionApi api,
        BagState bag,
        BagOperation operation
    )
    {
        var world = new ReadOnlyWorld().WithCrate(1, "one").WithParcel(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Parcel(20, "added while read-only");
        var crate = await PromotedCrateHolding(session, world, api, bag, unwritten);
        var parcels = (IList<Parcel>)crate.Parcels;

        await session.Initialize(api, crate.Parcels);

        if (operation != BagOperation.SetOverItself)
        {
            crate.Add(unwritten);
        }

        var index = parcels.IndexOf(unwritten);

        switch (operation)
        {
            case BagOperation.SetOverItself:
                parcels[index] = parcels[index];

                break;
            case BagOperation.ReplaceOneOfTwo:
                parcels[index] = PlacedIn(crate, 21);

                break;
            case BagOperation.RemoveOneOfTwo:
                parcels.Remove(unwritten);

                break;
            default:
                parcels.RemoveAt(index);

                break;
        }

        crate.Add(new Parcel(22, "added once writable"));
        await session.Flush(api);

        // The member stays once, and is never written; the replacement of the other occurrence is.
        var replaced = operation == BagOperation.ReplaceOneOfTwo;

        await Assert.That(parcels.Count(parcel => ReferenceEquals(parcel, unwritten))).IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "parcels")).Count().IsEqualTo(replaced ? 2 : 1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(22)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(20)");

        if (replaced)
        {
            await Assert.That(world.Binder.Calls).Contains("Add<Int32>(21)");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task ClearingABagThatKeepsNoSnapshotLeavesItsUnwrittenMemberToBeWrittenWhenAddedAgain(
        SessionApi api,
        BagState bag
    )
    {
        var world = new ReadOnlyWorld().WithCrate(1, "one").WithParcel(10, 1);
        await using var session = world.Factory.OpenSession();
        var unwritten = new Parcel(20, "added while read-only");
        var crate = await PromotedCrateHolding(session, world, api, bag, unwritten, unwritten);

        ((IList<Parcel>)crate.Parcels).Clear();

        // Nothing is versioned and no orphan is deleted: there is nothing to write for the removal.
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        crate.Add(unwritten);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "parcels")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(20)");
    }

    private static async ValueTask<Crate> PromotedCrateHolding(
        ISession session,
        ReadOnlyWorld world,
        SessionApi api,
        BagState bag,
        params Parcel[] unwritten
    )
    {
        session.DefaultReadOnly = true;

        var crate = (await session.Get<Crate, int>(api, 1))!;

        if (bag == BagState.Loaded)
        {
            await session.Initialize(api, crate.Parcels);
        }

        foreach (var parcel in unwritten)
        {
            crate.Add(parcel);
        }

        session.SetReadOnly(crate, false);
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        return crate;
    }

    private static Parcel PlacedIn(Crate crate, int id)
    {
        var parcel = new Parcel(id, "added once writable");

        parcel.PlaceIn(crate);

        return parcel;
    }

    private static Leaf PlacedIn(Folio folio, int id)
    {
        var leaf = new Leaf(id, "added once writable");

        leaf.PlaceIn(folio);

        return leaf;
    }

    /// <summary>
    /// Reads folio 1 read-only, adds <paramref name="unwritten"/> to its bag, promotes the folio and
    /// flushes: the members are part of the baseline although no row holds them.
    /// </summary>
    private static async ValueTask<Folio> PromotedFolioHolding(
        ISession session,
        ReadOnlyWorld world,
        SessionApi api,
        BagState bag,
        params Leaf[] unwritten
    )
    {
        var folio = await ReadOnlyFolio(session, api, bag);

        foreach (var leaf in unwritten)
        {
            folio.Add(leaf);
        }

        session.SetReadOnly(folio, false);
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();

        return folio;
    }

    /// <summary>Reads folio 1 read-only, its bag read or not as the test asks.</summary>
    private static async ValueTask<Folio> ReadOnlyFolio(
        ISession session,
        SessionApi api,
        BagState bag
    )
    {
        session.DefaultReadOnly = true;

        var folio = (await session.Get<Folio, int>(api, 1))!;

        if (bag == BagState.Loaded)
        {
            await session.Initialize(api, folio.Leaves);
        }

        return folio;
    }

    private static async ValueTask Promote(
        ISession session,
        SessionApi api,
        Promotion promotion,
        Folio folio
    )
    {
        if (promotion == Promotion.SetReadOnly)
        {
            session.SetReadOnly(folio, false);

            return;
        }

        session.DefaultReadOnly = false;

        await Assert.That(await session.Get<Folio, int>(api, folio.Id)).IsSameReferenceAs(folio);
    }
}
