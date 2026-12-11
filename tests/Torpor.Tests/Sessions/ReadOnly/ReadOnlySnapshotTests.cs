using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The snapshot array of a read-only entry's type (ADR-0032, Decision 2): never allocated while
/// every entry is read-only, and allocated when an entry becomes new, not by the flush that
/// inserts it.
/// </summary>
public sealed class ReadOnlySnapshotTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyOnlyTypeNeverAllocatesItsSnapshotArray(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one")
            .WithFolio(2, "two")
            .WithLeaf(10, 1)
            .WithLeaf(20, 2);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var listed = await session.Query<Folio>().Fetch(FolioAssociations.Leaves).List(api);

        listed[0].Title = "ignored";
        await session.Flush(api);
        session.Delete(listed[1]);
        await session.Flush(api);

        await Assert.That(TrackerOf<Folio>(session).SnapshotCapacity).IsEqualTo(0);
        await Assert.That(TrackerOf<Leaf>(session).SnapshotCapacity).IsEqualTo(0);
        await Assert.That(world.WritesTo("DELETE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewInstanceMadeReadOnlyIsInsertedAndStaysReadOnly(SessionApi api)
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var folio = new Folio(1, "new");

        session.Add(folio);
        session.SetReadOnly(folio, true);
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "folios")).Count().IsEqualTo(1);
        await Assert.That(session.IsReadOnly(folio)).IsTrue();

        folio.Title = "not written";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAddThatCancelsTheDeleteOfAnUnseenInstanceMakesItNewWithItsSnapshotArray(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;
        await session.Get<Folio, int>(api, 1);

        var unseen = new Folio(2, "unseen");

        session.Delete(unseen);

        await Assert.That(TrackerOf<Folio>(session).SnapshotCapacity).IsEqualTo(0);

        session.Add(unseen);

        // Allocated when the entry became new, as Add allocates it: not by the flush that accepts it.
        await Assert.That(TrackerOf<Folio>(session).SnapshotCapacity).IsGreaterThan(0);
        await Assert.That(session.IsReadOnly(unseen)).IsFalse();

        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "folios")).IsEmpty();
    }

    private static EntityTracker<TEntity> TrackerOf<TEntity>(ISession session)
        where TEntity : class => ((Session)session).ExistingTrackerOf<TEntity>()!;
}
