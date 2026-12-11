using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The snapshot array of a read-only entry's type (ADR-0032, Decision 2): allocated when an entry
/// becomes new, not by the flush that inserts it.
/// </summary>
public sealed class ReadOnlySnapshotTests
{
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
