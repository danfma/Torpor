using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// An entity mapped <c>Mutable(false)</c> (ADR-0032, Decision 7): it is inserted and deleted like
/// any other, every instance is read-only from its load or its <c>Add</c> on whatever the session's
/// default or the call says, a change made in memory is never written, it is never promoted and
/// cannot be made writable, and its type never captures, compares or allocates a snapshot.
/// </summary>
public sealed class ImmutableEntitiesTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAddedImmutableInstanceIsInsertedAndReadOnlyFromItsAddOn(SessionApi api)
    {
        var world = new ReadOnlyWorld();
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();
        var notice = new Notice(1, "new");

        notice.Tag(new NoticeTag(10, "first"));
        session.Add(notice);

        await Assert.That(session.IsReadOnly(notice)).IsTrue();

        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "notices")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("INSERT", "notice_tags")).Count().IsEqualTo(1);
        await Assert.That(session.IsReadOnly(notice)).IsTrue();

        notice.Text = "changed";

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "notices")).IsEmpty();
        await Assert.That(log).IsEmpty();
        await Assert.That(FootprintOf<Notice>(session).SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadedImmutableInstanceIsReadOnlyWhateverTheModeAskedAndNeverPromoted(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithNotice(1, "one")
            .WithNotice(2, "two")
            .WithNotice(3, "three");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        var byGet = await session.Get<Notice, int>(api, 1);
        var byCriteria = await session
            .Query<Notice>()
            .Where(NoticeColumns.Id.Eq(2))
            .SetReadOnly(false)
            .UniqueResult(api);
        var byNative = await session
            .CreateSQLQuery($"SELECT * FROM \"notices\" WHERE \"id\" = {3}")
            .SetReadOnly(false)
            .AddEntity<Notice>()
            .UniqueResult(api);

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(byGet!)).IsTrue();
        await Assert.That(session.IsReadOnly(byCriteria!)).IsTrue();
        await Assert.That(session.IsReadOnly(byNative!)).IsTrue();

        // A writable explicit read of each, which would promote a read-only instance, keeps them.
        var listed = await session.Query<Notice>().SetReadOnly(false).List(api);

        await Assert
            .That(listed)
            .IsEquivalentTo(new[] { byGet!, byCriteria!, byNative! }, CollectionOrdering.Matching);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();
        await Assert.That(await session.Get<Notice, int>(api, 1)).IsSameReferenceAs(byGet);
        await Assert.That(session.IsReadOnly(byGet!)).IsTrue();
        await Assert.That(log).IsEmpty();
        await Assert.That(FootprintOf<Notice>(session).SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChangeToALoadedImmutableInstanceIsNeverCapturedComparedOrWritten(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithNotice(1, "one");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var notice = await session.Get<Notice, int>(api, 1);

        notice!.Text = "changed";

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(log).IsEmpty();
        await Assert.That(notice.Version).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadedImmutableInstanceIsDeletedWithItsVersionChecked(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithNotice(1, "one", version: 4);
        await using var session = world.Factory.OpenSession();
        var notice = await session.Get<Notice, int>(api, 1);

        session.Delete(notice!);

        await Assert.That(session.IsReadOnly(notice!)).IsTrue();

        await session.Flush(api);

        await Assert.That(world.WritesTo("DELETE", "notices").Single()).Contains("\"version\" = $");
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(4)");
        await Assert.That(session.Contains(notice!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnseenImmutableDeleteThatAnAddCancelsIsInsertedReadOnlyWithoutASnapshotArray(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var notice = new Notice(1, "unseen");

        session.Delete(notice);

        await Assert.That(session.IsReadOnly(notice)).IsTrue();

        session.Add(notice);

        await Assert.That(session.IsReadOnly(notice)).IsTrue();

        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "notices")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("DELETE", "notices")).IsEmpty();
        await Assert.That(session.IsReadOnly(notice)).IsTrue();
        await Assert.That(FootprintOf<Notice>(session).SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetReadOnlyFalseOfAnImmutableInstanceIsRefusedAndTrueChangesNothing(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithNotice(1, "one");
        await using var session = world.Factory.OpenSession();
        var loaded = await session.Get<Notice, int>(api, 1);
        var added = new Notice(2, "new");

        session.Add(added);

        foreach (var notice in new[] { loaded!, added })
        {
            await Assert
                .That(() => session.SetReadOnly(notice, false))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("Mutable(false)");

            session.SetReadOnly(notice, true);

            await Assert.That(session.IsReadOnly(notice)).IsTrue();
        }

        loaded!.Text = "changed";
        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "notices")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("UPDATE", "notices")).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AForceLockOfAnImmutableInstanceIsRefusedAndARowLockIsAllowed(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithNotice(1, "one");
        await using var session = world.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var notice = await session.Get<Notice, int>(api, 1);

        await Assert
            .That(async () => await session.Lock(api, notice!, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");
        await Assert
            .That(async () => await session.Get<Notice, int>(api, 1, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");

        await session.Lock(api, notice!, LockMode.Upgrade);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(session.IsReadOnly(notice!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChangedCollectionOfALoadedImmutableOwnerIsRefusedAtTheFlush(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithNotice(1, "one").WithTag(10, 1);
        await using var session = world.Factory.OpenSession();
        var notice = await session.Get<Notice, int>(api, 1);

        await session.Initialize(api, notice!.Tags);
        notice.Tag(new NoticeTag(11, "second"));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");
        await Assert.That(world.Writes).IsEmpty();
    }

    private static TrackerFootprint FootprintOf<TEntity>(ISession session)
        where TEntity : class => ((Session)session).FootprintOf<TEntity>();
}
