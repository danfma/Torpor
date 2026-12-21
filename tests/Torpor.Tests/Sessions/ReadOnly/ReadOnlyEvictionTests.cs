using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// Read-only entries under <c>Evict</c>, <c>Clear</c>, compaction and <c>Contains</c> (ADR-0032,
/// Decision 9, over ADR-0031): the mode leaves with its entry, a later load starts over in its own
/// mode, and a compaction keeps every live entry's mode.
/// </summary>
public sealed class ReadOnlyEvictionTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedReadOnlyEntityIsForgottenAndALaterLoadTakesItsOwnMode(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var evicted = await session.Get<Folio, int>(api, 1);

        session.Evict(evicted!);
        session.Evict(evicted!);

        await Assert.That(session.Contains(evicted!)).IsFalse();
        await Assert.That(() => session.IsReadOnly(evicted!)).Throws<InvalidOperationException>();

        session.DefaultReadOnly = false;

        var reloaded = await session.Get<Folio, int>(api, 1);

        await Assert.That(reloaded).IsNotSameReferenceAs(evicted);
        await Assert.That(session.IsReadOnly(reloaded!)).IsFalse();

        reloaded!.Title = "written";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAReadOnlyEntityMarkedForDeletionDiscardsItsDelete(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.Delete(folio!);
        session.Evict(folio!);
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAReadOnlyOwnerEvictsTheMembersOfItsCollection(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        await session.Initialize(api, folio!.Leaves);

        var leaf = folio.Leaves.Single();

        session.Evict(folio);

        await Assert.That(session.Contains(folio)).IsFalse();
        await Assert.That(session.Contains(leaf)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClearForgetsEveryReadOnlyEntityAndTheNextLoadsStartOver(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();
        var writable = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<Folio, int>(api, 2);

        session.Clear();

        await Assert.That(session.Contains(writable!)).IsFalse();
        await Assert.That(session.Contains(readOnly!)).IsFalse();

        session.DefaultReadOnly = false;

        var reloaded = await session.Get<Folio, int>(api, 2);

        reloaded!.Title = "written";
        await session.Flush(api);

        await Assert.That(session.IsReadOnly(reloaded)).IsFalse();
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACompactionKeepsTheModeOfEveryLiveEntry(SessionApi api)
    {
        var world = new ReadOnlyWorld();

        for (var id = 1; id <= 24; id++)
        {
            world.WithFolio(id, $"folio {id}");
        }

        await using var session = world.Factory.OpenSession();
        var folios = new Folio[24];

        for (var id = 1; id <= 24; id++)
        {
            // Every other folio read-only, so the live ones move over slots of both modes.
            session.DefaultReadOnly = id % 2 == 0;
            folios[id - 1] = (await session.Get<Folio, int>(api, id))!;
        }

        var concrete = (Session)session;

        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(24);

        // 18 of 24 forgotten: at least 16 and half of the entries, so the table compacts.
        foreach (var folio in folios.Take(18))
        {
            session.Evict(folio);
        }

        // The 16th eviction left 16 of 24 forgotten and compacted the table to 8 slots; the last two
        // are forgotten in place, below the threshold.
        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(8);

        var live = folios.Skip(18).ToArray();

        foreach (var folio in live)
        {
            await Assert.That(session.IsReadOnly(folio)).IsEqualTo(folio.Id % 2 == 0);

            folio.Title = "changed";
        }

        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(3);
        await Assert
            .That(world.Binder.Calls.Count(call => call == "Add<String>(changed)"))
            .IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ContainsAnswersForAReadOnlyInstanceUntilItIsMarkedForDeletion(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        await Assert.That(session.Contains(folio!)).IsTrue();

        session.Delete(folio!);

        await Assert.That(session.Contains(folio!)).IsFalse();
        await Assert.That(session.IsReadOnly(folio!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AReentrantSetReadOnlyOfAnotherEntryDuringFindUpdateSkipsThatEntry(
        SessionApi api,
        bool firstDirty
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        var first = (await session.Get<Folio, int>(api, 1))!;
        var second = (await session.Get<Folio, int>(api, 2))!;

        if (firstDirty)
        {
            first.Title = "one-changed";
        }

        second.Title = "two-changed";

        PersistenceLog.OnChanges(entity =>
        {
            if (ReferenceEquals(entity, first))
            {
                session.SetReadOnly(second, true);
            }
        });

        try
        {
            await session.Flush(api);
        }
        finally
        {
            PersistenceLog.OnChanges(null);
        }

        await Assert.That(session.IsReadOnly(second)).IsTrue();
        await Assert.That(log).DoesNotContain("Changes 2");
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(firstDirty ? 1 : 0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReentrantSetReadOnlyOfTheCurrentEntryDuringFindUpdateSkipsThatEntry(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        var first = (await session.Get<Folio, int>(api, 1))!;
        var second = (await session.Get<Folio, int>(api, 2))!;

        first.Title = "one-changed";
        second.Title = "two-changed";

        PersistenceLog.OnChanges(entity =>
        {
            if (ReferenceEquals(entity, first))
            {
                session.SetReadOnly(first, true);
            }
        });

        try
        {
            await session.Flush(api);
        }
        finally
        {
            PersistenceLog.OnChanges(null);
        }

        await Assert.That(session.IsReadOnly(first)).IsTrue();
        await Assert.That(session.IsReadOnly(second)).IsFalse();
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<String>(two-changed)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<String>(one-changed)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReentrantSetReadOnlyOfTheCurrentEntryInLoopTwoSkipsThatEntry(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one")
            .WithFolio(2, "two")
            .WithFolio(3, "three");

        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var existingReadOnly = (await session.Get<Folio, int>(api, 1))!;

        session.DefaultReadOnly = false;

        var second = (await session.Get<Folio, int>(api, 2))!;
        var third = (await session.Get<Folio, int>(api, 3))!;

        second.Title = "two-changed";
        third.Title = "three-changed";

        PersistenceLog.OnChanges(entity =>
        {
            if (ReferenceEquals(entity, second))
            {
                session.SetReadOnly(second, true);
            }
        });

        try
        {
            await session.Flush(api);
        }
        finally
        {
            PersistenceLog.OnChanges(null);
        }

        await Assert.That(session.IsReadOnly(existingReadOnly)).IsTrue();
        await Assert.That(session.IsReadOnly(second)).IsTrue();
        await Assert.That(session.IsReadOnly(third)).IsFalse();
        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
        await Assert.That(world.Binder.Calls).Contains("Add<String>(three-changed)");
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<String>(two-changed)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReentrantSetReadOnlyDuringCascadeCollectionsVisitsTheOwnerAsReadOnly(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        var first = (await session.Get<Folio, int>(api, 1))!;
        var second = (await session.Get<Folio, int>(api, 2))!;

        second.Add(new Leaf(20, "queued"));

        PersistenceLog.OnCascade(entity =>
        {
            if (ReferenceEquals(entity, first))
            {
                session.SetReadOnly(second, true);
            }
        });

        try
        {
            await Assert
                .That(async () => await session.Flush(api))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("of the read-only 'Torpor.Tests.Sessions.ReadOnly.Folio'");
        }
        finally
        {
            PersistenceLog.OnCascade(null);
        }

        await Assert.That(session.IsReadOnly(second)).IsTrue();
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CancellingPendingAddsCompactsSparseEntriesWithoutAWriteFlush(SessionApi api)
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();

        // 20 sequential Add+Delete cycles: the 16th forget leaves 16/16 forgotten and compacts to 0,
        // so after 20 cycles only 4 slots remain (below the 16-slot compaction threshold).
        for (var id = 1; id <= 20; id++)
        {
            var folio = new Folio(id, $"folio {id}");

            session.Add(folio);
            session.Delete(folio);

            var leaf = new Leaf(id, $"leaf {id}");

            session.Add(leaf);
            session.Delete(leaf);
        }

        var concrete = (Session)session;

        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(4);
        await Assert.That(concrete.FootprintOf<Leaf>().EntrySlots).IsEqualTo(4);

        await session.Flush(api);

        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(4);
        await Assert.That(concrete.FootprintOf<Leaf>().EntrySlots).IsEqualTo(4);
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    public async Task DeletingPendingAddOwnersCompactsEvenWhenCascadeForgottenThrows()
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var folios = new Folio[16];

        for (var id = 1; id <= 16; id++)
        {
            folios[id - 1] = new Folio(id, $"folio {id}");
            session.Add(folios[id - 1]);
        }

        foreach (var folio in folios.Take(15))
        {
            session.Delete(folio);
        }

        var concrete = (Session)session;

        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(16);

        var boom = new InvalidOperationException("cascade forgotten failed");

        PersistenceLog.OnCascade(entity =>
        {
            if (ReferenceEquals(entity, folios[15]))
            {
                throw boom;
            }
        });

        try
        {
            await Assert
                .That(() => session.Delete(folios[15]))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("cascade forgotten failed");
        }
        finally
        {
            PersistenceLog.OnCascade(null);
        }

        await Assert.That(concrete.FootprintOf<Folio>().EntrySlots).IsEqualTo(0);
    }
}
