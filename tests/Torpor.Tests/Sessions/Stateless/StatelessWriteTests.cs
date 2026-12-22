using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.ReadOnly;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The single writes of a stateless session (ADR-0033, Decision 2): the statement and the
/// parameters of an insert, an update and a delete, each sent before the call returns, with no
/// snapshot, no cascade and no dirty check, and a version moved only once the statement succeeded.
/// </summary>
public sealed class StatelessWriteTests
{
    private const string InsertCrate =
        "INSERT INTO \"crates\" (\"id\", \"title\", \"version\", \"depot_id\") VALUES ($1, $2, $3, $4)";

    private const string UpdateCrate =
        "UPDATE \"crates\" SET \"title\" = $1, \"depot_id\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5";

    private const string DeleteCrate =
        "DELETE FROM \"crates\" WHERE \"id\" = $1 AND \"version\" = $2";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefusedSingleUpdateLeavesTheSourceIdle(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        var foreign = TenantBasket.Create(1, StatelessWorld.Foreign);

        using var session = world.Open();

        var source = ((StatelessSession)session).WritesOf<TenantBasket>();

        await Assert
            .That(async () => await session.Update(api, foreign))
            .Throws<TenantMismatchException>();

        await Assert.That(source.IsIdle).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertSendsEveryColumnAtOnceAndCommitsOnItsOwn(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title") { Version = 5 };

        crate.StoreAt(9);
        await session.Insert(api, crate);

        await Assert.That(world.Texts).IsEquivalentTo([InsertCrate], CollectionOrdering.Matching);
        await Assert
            .That(Bound(world))
            .IsEqualTo("Add<Int32>(1)|Add<String>(title)|Add<Int32>(5)|Add<Int32>(9)");
        await Assert.That(world.Driver.Events).IsEqualTo("open,execute");
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertWritesTheKeyOfALoadedAndOfAnUnloadedReferenceAndNothingElse(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var loaded = new Crate(1, "loaded");
        var unloaded = new Crate(2, "unloaded");

        loaded.StoreIn(new Depot(7, "depot"));
        unloaded.StoreAt(8);

        await session.Insert(api, loaded);
        await session.Insert(api, unloaded);

        await Assert
            .That(world.Texts)
            .IsEquivalentTo([InsertCrate, InsertCrate], CollectionOrdering.Matching);
        await Assert
            .That(Bound(world))
            .IsEqualTo(
                "Add<Int32>(1)|Add<String>(loaded)|Add<Int32>(0)|Add<Int32>(7)|Add<Int32>(2)|Add<String>(unloaded)|Add<Int32>(0)|Add<Int32>(8)"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateSetsEveryUpdatableColumnAndChecksTheVersionTheInstanceCarries(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title") { Version = 5 };

        crate.StoreAt(9);
        await session.Update(api, crate);

        await Assert.That(world.Texts).IsEquivalentTo([UpdateCrate], CollectionOrdering.Matching);
        await Assert
            .That(Bound(world))
            .IsEqualTo(
                "Add<String>(title)|Add<Int32>(9)|Add<Int32>(6)|Add<Int32>(1)|Add<Int32>(5)"
            );
        await Assert.That(world.Driver.Events).IsEqualTo("open,execute");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateMovesTheCounterVersionOnlyAfterItSucceededSoTheNextOneChecksTheRowsValue(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title") { Version = 5 };

        await session.Update(api, crate);

        await Assert.That(crate.Version).IsEqualTo(6);

        await session.Update(api, crate);

        await Assert.That(crate.Version).IsEqualTo(7);
        await Assert.That(world.Texts).Count().IsEqualTo(2);
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(6)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateThatAffectedNoRowIsStaleAndLeavesTheInstanceAsItWasAndTheSessionOpen(
        SessionApi api
    )
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var session = world.Open();
        var crate = new Crate(1, "title") { Version = 5 };

        await Assert
            .That(async () => await session.Update(api, crate))
            .Throws<StaleObjectStateException>();

        await Assert.That(crate.Version).IsEqualTo(5);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        world.Affected = 1;
        await session.Update(api, crate);

        await Assert.That(crate.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteBindsTheIdentifierAndTheVersionAndReadsNoRowFirst(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title") { Version = 5 };

        await session.Delete(api, crate);

        await Assert.That(world.Texts).IsEquivalentTo([DeleteCrate], CollectionOrdering.Matching);
        await Assert.That(Bound(world)).IsEqualTo("Add<Int32>(1)|Add<Int32>(5)");
        await Assert.That(world.Driver.Events).IsEqualTo("open,execute");
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteThatAffectedNoRowIsStaleWhateverTheVersion(SessionApi api)
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var session = world.Open();

        await Assert
            .That(async () => await session.Delete(api, new Crate(1, "versioned")))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await session.Delete(api, new Marker(2)))
            .Throws<StaleObjectStateException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CollectionsAreIgnoredByEveryWriteAndNothingCascades(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title");
        var slats = crate.Slats;

        crate.Add(new Slat(10, "first"));
        crate.Add(new Slat(11, "second"));

        await session.Insert(api, crate);
        await session.Update(api, crate);
        await session.Delete(api, crate);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(world.Texts).All().Satisfy(text => text.Contains("\"crates\""));
        await Assert.That(crate.Slats).IsSameReferenceAs(slats);
        await Assert.That(crate.Slats).IsTypeOf<List<Slat>>();
        await Assert.That(crate.Slats).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGeneratedVersionIsStoredAfterAnInsertAndAnUpdateAndCheckedByTheNextOne(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var tote = new Tote(2, "name");

        world.Driver.Returned.Add(100u);
        await session.Insert(api, tote);

        await Assert.That(tote.RowVersion).IsEqualTo(100u);

        world.Driver.Returned.Add(101u);
        await session.Update(api, tote);

        await Assert.That(tote.RowVersion).IsEqualTo(101u);
        await Assert
            .That(world.Texts)
            .IsEquivalentTo(
                [
                    "INSERT INTO \"totes\" (\"id\", \"name\") VALUES ($1, $2) RETURNING \"xmin\"",
                    "UPDATE \"totes\" SET \"name\" = $1 WHERE \"id\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\"",
                ],
                CollectionOrdering.Matching
            );
        await Assert.That(Bound(world)).EndsWith("Add<Int32>(2)|Add<Int32>(100)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleGeneratedVersionUpdateStoresNothingAndLeavesTheSessionOpen(
        SessionApi api
    )
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var session = world.Open();
        var tote = new Tote(2, "name") { RowVersion = 7 };

        world.Driver.Returned.Add(null);

        await Assert
            .That(async () => await session.Update(api, tote))
            .Throws<StaleObjectStateException>();

        await Assert.That(tote.RowVersion).IsEqualTo(7u);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateOfAnEntityMappedMutableFalseIsRefusedBeforeAnySql(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var notice = new Notice(1, "text");

        await Assert
            .That(async () => await session.Update(api, notice))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");

        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await session.Insert(api, notice);
        await session.Delete(api, notice);

        await Assert.That(world.Texts).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateOfAnEntityWithNothingToSetIsRefusedBeforeAnySql(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(async () => await session.Update(api, new Marker(1)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column a stateless update can set");

        await Assert.That(world.Texts).IsEmpty();

        await session.Insert(api, new Marker(1));
        await session.Delete(api, new Marker(1));

        await Assert.That(world.Texts).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheInsertOfAKeyOwningChildIsRefusedAndItsUpdateAndDeleteAreNot(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var cargo = new Cargo(1, "note");

        await Assert
            .That(async () => await session.Insert(api, cargo))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "key-owning collection 'Torpor.Tests.Sessions.Stateless.Dock._cargo'"
            );

        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await session.Update(api, cargo);
        await session.Delete(api, cargo);

        await Assert
            .That(world.Texts)
            .IsEquivalentTo(
                [
                    "UPDATE \"cargo\" SET \"note\" = $1 WHERE \"id\" = $2",
                    "DELETE FROM \"cargo\" WHERE \"id\" = $1",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefusedCallIsAUsageErrorThatSendsAndHoldsNothing(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(async () => await session.Insert<Crate>(api, null!))
            .Throws<ArgumentNullException>();
        await Assert
            .That(async () => await session.Insert(api, new Unmapped()))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping");

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADisposedSessionRefusesEveryWrite(SessionApi api)
    {
        var world = new StatelessWorld();
        var session = world.Open();

        await session.DisposeAsync();

        await Assert
            .That(async () => await session.Insert(api, new Marker(1)))
            .Throws<ObjectDisposedException>();
        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
    }

    [Test]
    public async Task ACancelledTokenReturnsACancelledTaskAndSendsAndFillsNothing()
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        using var cancelled = new CancellationTokenSource();
        var inserted = TenantBasket.Create(1);
        var updated = TenantBasket.Create(2);
        var deleted = TenantBasket.Create(3);

        await cancelled.CancelAsync();

        var insert = session.InsertAsync(inserted, cancelled.Token);
        var update = session.UpdateAsync(updated, cancelled.Token);
        var delete = session.DeleteAsync(deleted, cancelled.Token);

        await Assert.That(insert.IsCanceled).IsTrue();
        await Assert.That(update.IsCanceled).IsTrue();
        await Assert.That(delete.IsCanceled).IsTrue();
        await Assert.That(inserted.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(updated.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(deleted.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NoCallCapturesASnapshotComparesOneOrCreatesATracker(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        await using var session = world.Open();
        var log = PersistenceLog.Start();
        var crate = new Crate(1, "title");

        await session.Insert(api, crate);
        await session.Update(api, crate);
        await session.Delete(api, crate);

        Crate[] batch = [new Crate(2, "second"), new Crate(3, "third")];

        await session.InsertMultiple(api, batch);
        await session.UpdateMultiple(api, batch);
        await session.DeleteMultiple(api, batch);

        world.ReturnsCrates((1, "loaded", 0, 10));
        var loaded = (await session.Get<Crate, int>(api, 1))!;

        world.ReturnsCrates((1, "refreshed", 0, 10));
        await session.Refresh(api, loaded);

        world.ReturnsCrates((1, "listed", 0, 10));
        world.ReturnsDepots((10, "depot"));
        _ = await session.Query<Crate>().Fetch(CrateAssociations.Depot).List(api);

        world.ReturnsCrates((1, "native", 0, 10));
        _ = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>()
            .List(api);

        var trackers = ReachableTrackers(session);

        await Assert.That(log.SequenceEqual(["Refresh 1"])).IsTrue();
        await Assert.That(trackers).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheWriteSourceHoldsNothingAfterACallSuccessfulOrNot(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Tote>();
        var tote = new Tote(2, "name");

        world.Driver.Returned.Add(100u);
        await session.Insert(api, tote);

        await Assert.That(source.IsIdle).IsTrue();

        world.Affected = 0;
        world.Driver.Returned.Add(null);

        await Assert
            .That(async () => await session.Update(api, tote))
            .Throws<StaleObjectStateException>();

        await Assert.That(source.IsIdle).IsTrue();

        world.Binder.FailsNext = true;

        await Assert.That(async () => await session.Delete(api, tote)).Throws<FormatException>();
        await Assert.That(source.IsIdle).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACallFromAConverterWhileTheStatementBindsIsRefused(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var inner = default(Exception);

        world.Binder.WhileBinding = () =>
        {
            try
            {
                session.Insert(new Marker(9));
            }
            catch (InvalidOperationException failure)
            {
                inner = failure;
            }
        };

        await session.Insert(api, new Marker(1));

        await Assert.That(inner).IsNotNull();
        await Assert.That(inner!.Message).Contains("still executing");
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    /// <summary>
    /// The trackers reachable from the session through the fields of the session's own objects (its
    /// write sources and what they hold), which is where a tracker created by any call would be kept.
    /// </summary>
    private static List<object> ReachableTrackers(object root)
    {
        var found = new List<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<object>([root]);

        while (pending.TryDequeue(out var current))
        {
            if (!seen.Add(current))
            {
                continue;
            }

            if (current is EntityTracker)
            {
                found.Add(current);
            }

            if (current is Array array)
            {
                foreach (var element in array)
                {
                    Visit(element, pending);
                }

                continue;
            }

            for (var type = current.GetType(); type is not null; type = type.BaseType)
            {
                foreach (
                    var field in type.GetFields(
                        BindingFlags.Instance
                            | BindingFlags.NonPublic
                            | BindingFlags.Public
                            | BindingFlags.DeclaredOnly
                    )
                )
                {
                    if (!field.FieldType.IsValueType || !field.FieldType.IsPrimitive)
                    {
                        Visit(field.GetValue(current), pending);
                    }
                }
            }
        }

        return found;
    }

    private static void Visit(object? value, Queue<object> pending)
    {
        if (
            value is not null
                && value.GetType().Namespace is { } space
                && space.StartsWith("Torpor.Sessions", StringComparison.Ordinal)
            || value is Array
        )
        {
            pending.Enqueue(value!);
        }
    }

    private static string Bound(StatelessWorld world) => string.Join("|", world.Binder.Calls);

    private sealed class Unmapped;
}
