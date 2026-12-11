using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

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

    [Test]
    [Arguments(SessionApi.Sync, Promotion.Get)]
    [Arguments(SessionApi.Async, Promotion.Get)]
    [Arguments(SessionApi.Sync, Promotion.SetReadOnly)]
    [Arguments(SessionApi.Async, Promotion.SetReadOnly)]
    public async Task AMemberAddedWhileTheOwnerWasReadOnlyIsNotWrittenAfterAPromotion(
        SessionApi api,
        Promotion promotion
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = (await session.Get<Folio, int>(api, 1))!;

        folio.Add(new Leaf(20, "queued while read-only"));
        await Promote(session, api, promotion, folio);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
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
