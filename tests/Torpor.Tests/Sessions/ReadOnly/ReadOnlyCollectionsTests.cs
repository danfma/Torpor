using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The collections of a read-only owner (ADR-0032, Decision 4): they load as a writable owner's do,
/// a membership change is refused at the flush and dirty for <c>IsDirty()</c>, and a writable
/// member's own change is written.
/// </summary>
public sealed class ReadOnlyCollectionsTests
{
    private const string Refusal =
        "Make the owner writable with ISession.SetReadOnly(owner, false)";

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
}
