using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// Read-only entities in the session (ADR-0032, Decisions 1, 2, 5 and 6): what the mode means for
/// one entry, how it is read and changed, and the writes it allows and refuses.
/// </summary>
public sealed class ReadOnlyEntitiesTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheDefaultModeIsWritableAndChangingItLeavesTheEntitiesAlreadyTracked(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        await Assert.That(session.DefaultReadOnly).IsFalse();

        var writable = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<Folio, int>(api, 2);

        await Assert.That(session.IsReadOnly(writable!)).IsFalse();
        await Assert.That(session.IsReadOnly(readOnly!)).IsTrue();

        session.DefaultReadOnly = false;

        await Assert.That(session.IsReadOnly(readOnly!)).IsTrue();
    }

    [Test]
    public async Task ReadingTheDefaultNeverThrowsAndSettingItOnADisposedSessionDoes()
    {
        var world = new ReadOnlyWorld();
        var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;
        session.Dispose();

        await Assert.That(session.DefaultReadOnly).IsTrue();
        await Assert.That(() => session.DefaultReadOnly = false).Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    public async Task ANativeQueryReadsInTheDefaultItRunsWithNotTheOneItWasMadeWith(
        SessionApi api,
        bool readOnly
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = !readOnly;

        var query = session.CreateSQLQuery($"SELECT * FROM \"folios\"").AddEntity<Folio>();

        session.DefaultReadOnly = readOnly;

        var listed = await query.List(api);

        await Assert.That(session.IsReadOnly(listed.Single())).IsEqualTo(readOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyEntityIsNeverCapturedNorComparedAndItsChangeIsNotWritten(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        folio!.Title = "changed";

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(log).IsEmpty();
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityAddedUnderTheReadOnlyDefaultIsWritable(SessionApi api)
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var folio = new Folio(1, "new");

        session.DefaultReadOnly = true;
        session.Add(folio);

        await Assert.That(session.IsReadOnly(folio)).IsFalse();

        await session.Flush(api);

        folio.Title = "changed";

        await session.Flush(api);

        await Assert.That(world.WritesTo("INSERT", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
    }

    [Test]
    public async Task TheModeOfAnUntrackedOrUnmappedInstanceIsRefused()
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var untracked = new Folio(1, "never seen");

        await Assert
            .That(() => session.IsReadOnly(untracked))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is not tracked by this session");
        await Assert
            .That(() => session.SetReadOnly(untracked, true))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is not tracked by this session");
        await Assert
            .That(() => session.IsReadOnly(new Unmapped()))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping in this session factory");
        await Assert
            .That(() => session.SetReadOnly<Folio>(null!, true))
            .Throws<ArgumentNullException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInstanceDeletedByAFlushHasNoModeAnyMore(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.Delete(folio!);
        await session.Flush(api);

        await Assert.That(() => session.IsReadOnly(folio!)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetReadOnlyTrueDropsAChangeMadeWhileTheInstanceWasWritable(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();
        var folio = await session.Get<Folio, int>(api, 1);

        folio!.Title = "dropped";
        session.SetReadOnly(folio, true);
        session.SetReadOnly(folio, true);

        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetReadOnlyFalseTakesTheCurrentStateAsTheBaselineAndWritesTheNextChange(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one", version: 3);
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        folio!.Title = "baseline";
        session.SetReadOnly(folio, false);

        await Assert.That(log).Count().IsEqualTo(1);
        await Assert.That(log[0]).IsEqualTo("Capture 1");
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
        // The baseline is the changed state: nothing to write.
        await Assert.That(session.IsDirty()).IsFalse();

        folio.Title = "written";
        await session.Flush(api);

        var updates = world.WritesTo("UPDATE", "folios");

        await Assert.That(updates).Count().IsEqualTo(1);
        await Assert.That(updates[0]).Contains("\"version\" = $");
        await Assert.That(world.Binder.Calls).Contains("Add<String>(written)");
        await Assert.That(world.Binder.Calls).Contains("Add<Int32>(3)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyInstanceMarkedForDeletionAnswersAndKeepsItsModeWhenTheDeleteIsCancelled(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var kept = await session.Get<Folio, int>(api, 1);
        var promoted = await session.Get<Folio, int>(api, 2);

        session.Delete(kept!);
        session.Delete(promoted!);

        await Assert.That(session.IsReadOnly(kept!)).IsTrue();

        session.SetReadOnly(promoted!, false);
        session.Add(kept!);
        session.Add(promoted!);
        kept!.Title = "not written";
        promoted!.Title = "written";
        await session.Flush(api);

        await Assert.That(session.IsReadOnly(kept)).IsTrue();
        await Assert.That(session.IsReadOnly(promoted)).IsFalse();
        await Assert.That(world.WritesTo("DELETE", "folios")).IsEmpty();
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<String>(written)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAReadOnlyOwnerDeletesItsMembersAndChecksTheVersionItWasReadWith(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one", version: 4).WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.Delete(folio!);
        await session.Flush(api);

        await Assert.That(world.WritesTo("DELETE", "leaves")).Count().IsEqualTo(1);
        await Assert
            .That(world.WritesTo("DELETE", "folios").Single())
            .IsEqualTo("DELETE FROM \"folios\" WHERE \"id\" = $1 AND \"version\" = $2");
        await Assert.That(world.Binder.Calls[^2]).IsEqualTo("Add<Int32>(1)");
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(4)");
        await Assert.That(session.Contains(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteOfAReadOnlyEntityChecksTheRowCount(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.Delete(folio!);
        world.Affected = 0;

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefreshOverwritesAReadOnlyInstanceAndKeepsItReadOnly(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "read");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        world.WithFolio(1, "refreshed");

        await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>(EntityRefresh.Full)
            .List(api);

        await Assert.That(folio!.Title).IsEqualTo("refreshed");
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(log).Count().IsEqualTo(1);
        await Assert.That(log[0]).IsEqualTo("Refresh 1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AForceLockOfAReadOnlyInstanceIsRefusedAndARowLockIsAllowed(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1);

        await Assert
            .That(async () => await session.Lock(api, folio!, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("SetReadOnly(entity, false)");

        await session.Lock(api, folio!, LockMode.Upgrade);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(session.IsReadOnly(folio!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetUnderTheReadOnlyDefaultLocksTheRowAndKeepsItReadOnly(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1, LockMode.Upgrade);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(session.IsReadOnly(folio!)).IsTrue();
        await Assert
            .That(async () => await session.Get<Folio, int>(api, 1, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read-only");
        await Assert.That(world.Writes).IsEmpty();
    }

    private sealed class Unmapped;
}
