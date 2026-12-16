using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;
using Torpor.Tests.Diagnostics;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The multiple writes of a stateless session (ADR-0033, Decision 4): the execution each call gets
/// from the provider's batching and the place it runs in, the statements of every element exactly as
/// its single write, and a version moved only once the whole call succeeded.
/// </summary>
public sealed class StatelessMultipleWriteTests
{
    private const string Begun = "open,begin";

    private const string InTransaction = "execute-in-transaction";

    private const string InsertCrate =
        "INSERT INTO \"crates\" (\"id\", \"title\", \"version\", \"depot_id\") VALUES ($1, $2, $3, $4)";

    private const string UpdateCrate =
        "UPDATE \"crates\" SET \"title\" = $1, \"depot_id\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5";

    private const string DeleteCrate =
        "DELETE FROM \"crates\" WHERE \"id\" = $1 AND \"version\" = $2";

    [Test]
    [MatrixDataSource]
    public async Task InsertMultipleSendsItsRowsThroughTheExecutionOfTheTable(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);

        await scene.Session.InsertMultiple(api, StatelessInventory.Crates(3));

        var sent = (batching, place) switch
        {
            (WriteBatching.None, StatelessPlace.Outside) => Statements(Begun, 3),
            (WriteBatching.None, _) => Statements(Begun, 3),
            (WriteBatching.InTransaction, StatelessPlace.Outside) => $"{Begun},{InTransaction}",
            (WriteBatching.Atomic, StatelessPlace.Outside) => "open,execute",
            _ => $"{Begun},{InTransaction}",
        };

        await Assert.That(world.Driver.Events).IsEqualTo(sent);
        await Assert
            .That(world.Texts)
            .IsEquivalentTo([InsertCrate, InsertCrate, InsertCrate], CollectionOrdering.Matching);
        await Assert
            .That(world.Driver.BatchSizes)
            .IsEquivalentTo(BatchSizes(batching, 3), CollectionOrdering.Matching);

        // Only the implicit transaction of a call outside the session's own is committed by the call
        // (an atomic batch is its own transaction, in the server).
        await Assert
            .That(world.Driver.Commits)
            .IsEqualTo(place == StatelessPlace.Outside && batching != WriteBatching.Atomic ? 1 : 0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task UpdateMultipleAndDeleteMultipleRunInATransactionBecauseAStaleRowMustUndoTheOthers(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);

        await scene.Session.Run(api, many, StatelessInventory.Crates(3));

        var batched = batching != WriteBatching.None;
        var sent = batched ? $"{Begun},{InTransaction}" : Statements(Begun, 3);

        await Assert.That(world.Driver.Events).IsEqualTo(sent);
        await Assert
            .That(world.Driver.BatchSizes)
            .IsEquivalentTo(BatchSizes(batching, 3), CollectionOrdering.Matching);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
        await Assert.That(world.Driver.Commits).IsEqualTo(place == StatelessPlace.Outside ? 1 : 0);
    }

    [Test]
    [MatrixDataSource]
    public async Task AMultipleCallOfOneElementIsASingleWrite(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();

        await session.Run(api, many, StatelessInventory.Crates(1));

        await Assert.That(world.Driver.Events).IsEqualTo("open,execute");
        await Assert.That(world.Driver.BatchSizes).IsEmpty();
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryElementIsBoundAndSentExactlyAsItsSingleWriteInTheCollectionsOrder(
        SessionApi api
    )
    {
        foreach (var many in new[] { ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete })
        {
            var together = new StatelessWorld(batching: WriteBatching.Atomic);
            var apart = new StatelessWorld();

            await using (var session = together.Open())
            {
                await session.Run(api, many, CratesWithADepot());
            }

            await using (var session = apart.Open())
            {
                foreach (var crate in CratesWithADepot())
                {
                    await session.Run(api, many, [crate]);
                }
            }

            await Assert
                .That(together.Texts)
                .IsEquivalentTo(apart.Texts, CollectionOrdering.Matching);
            await Assert
                .That(together.Binder.Calls)
                .IsEquivalentTo(apart.Binder.Calls, CollectionOrdering.Matching);
        }
    }

    [Test]
    [MatrixDataSource]
    public async Task TheElementsAreBoundAndSentInTheCollectionsOrder(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();

        await session.Run(api, many, StatelessInventory.Crates(4));

        // The identifiers are 1 to 4, and every version bound is above them.
        await Assert
            .That(IdentifiersBound(world))
            .IsEquivalentTo([1, 2, 3, 4], CollectionOrdering.Matching);
    }

    [Test]
    [MatrixDataSource]
    public async Task TheSameInstanceTwiceIsNotDetectedAndTheDatabaseUndoesTheCall(
        [Matrix(ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        // The second statement of a versioned row finds no row, as it does once the first moved the
        // version: the call is sent as given, and the failure and the rollback are the database's.
        var world = new StatelessWorld(batching: WriteBatching.InTransaction)
        {
            AffectedAt = n => n == 2 ? 0 : 1,
        };
        await using var session = world.Open();
        var crate = StatelessInventory.Crates(1)[0];

        await Assert
            .That(async () => await session.Run(api, many, new[] { crate, crate }))
            .Throws<StaleObjectStateException>();

        await Assert.That(world.Texts).Count().IsEqualTo(2);
        await Assert
            .That(IdentifiersBound(world))
            .IsEquivalentTo([1, 1], CollectionOrdering.Matching);
        await Assert.That(crate.Version).IsEqualTo(5);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task DeleteMultipleInsideATransactionJoinsItAndNeverCommitsOrRollsBackOnItsOwn(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await scene.Session.DeleteMultiple(api, StatelessInventory.Crates(3));

        await Assert
            .That(world.Texts)
            .IsEquivalentTo([DeleteCrate, DeleteCrate, DeleteCrate], CollectionOrdering.Matching);
        await Assert
            .That(world.Driver.BatchSizes)
            .IsEquivalentTo(BatchSizes(batching, 3), CollectionOrdering.Matching);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);

        await scene.Transaction!.Commit(api);

        await Assert.That(world.Driver.Commits).IsEqualTo(1);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task DeleteMultipleInsideATransactionThatRollsBackLeavesTheSessionOpen(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await scene.Session.DeleteMultiple(api, StatelessInventory.Crates(3));
        await scene.Transaction!.Rollback(api);

        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheStatementsAreTheSingleWritesOfEveryType(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction);
        await using var session = world.Open();

        await session.InsertMultiple(api, StatelessInventory.Crates(2));
        await session.UpdateMultiple(api, StatelessInventory.Crates(2));
        await session.DeleteMultiple(api, StatelessInventory.Crates(2));

        await Assert
            .That(world.Texts)
            .IsEquivalentTo(
                [InsertCrate, InsertCrate, UpdateCrate, UpdateCrate, DeleteCrate, DeleteCrate],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [MatrixDataSource]
    public async Task UpdateMultipleMovesEveryCounterVersionOnlyAfterTheWholeCallSucceeded(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var crates = StatelessInventory.Crates(3);
        var seenWhileSending = new List<string>();

        world.Driver.OnExecute = () =>
            seenWhileSending.Add(string.Join(",", crates.Select(crate => crate.Version)));

        await session.UpdateMultiple(api, crates);

        await Assert
            .That(seenWhileSending)
            .Count()
            .IsEqualTo(batching == WriteBatching.None ? 3 : 1);
        await Assert.That(seenWhileSending).All().Satisfy(versions => versions.IsEqualTo("5,7,9"));
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8, 10], CollectionOrdering.Matching);

        // Each update checks the version the instance carried and sets the next one.
        await Assert
            .That(string.Join("|", world.Binder.Calls))
            .Contains("Add<Int32>(6)|Add<Int32>(1)|Add<Int32>(5)");
    }

    [Test]
    [MatrixDataSource]
    public async Task AGeneratedVersionIsStoredOnEveryElementOnlyOnceTheCallSucceeded(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(ManyWrites.Insert, ManyWrites.Update)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var totes = new[] { new Tote(1, "one"), new Tote(2, "two"), new Tote(3, "three") };

        world.Driver.Returned.AddRange([100u, 101u, 102u]);

        await session.Run(api, many, totes);

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([100u, 101u, 102u], CollectionOrdering.Matching);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task ACallThatChangesNothingBecauseItWasUndoneLeavesEveryGeneratedVersionAsItWas(
        [Matrix(WriteBatching.InTransaction, WriteBatching.None)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching) { AffectedAt = n => n == 2 ? 0 : 1 };
        await using var session = world.Open();
        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 7 },
            new Tote(2, "two") { RowVersion = 8 },
            new Tote(3, "three") { RowVersion = 9 },
        };

        world.Driver.Returned.AddRange([100u, null, 102u]);

        await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([7u, 8u, 9u], CollectionOrdering.Matching);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnyCollectionIsAccepted(
        [Matrix(Container.Array, Container.List, Container.Set, Container.Queue)] Container kind,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction);
        await using var session = world.Open();

        await session.UpdateMultiple(api, As(kind, StatelessInventory.Crates(3)));

        await Assert
            .That(world.Texts)
            .IsEquivalentTo([UpdateCrate, UpdateCrate, UpdateCrate], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAtomicBatchIsOneStatementActivityAndAnImplicitTransactionOfStatementsIsOneEach(
        SessionApi api
    )
    {
        using var capture = new ActivityCapture();

        foreach (
            var (batching, many, expected) in new[]
            {
                (WriteBatching.Atomic, ManyWrites.Insert, 1),
                (WriteBatching.InTransaction, ManyWrites.Update, 1),
                (WriteBatching.None, ManyWrites.Update, 3),
            }
        )
        {
            var before = capture.Statements.Count;
            var world = new StatelessWorld(batching: batching);
            await using var session = world.Open();

            await session.Run(api, many, StatelessInventory.Crates(3));

            await Assert.That(capture.Statements.Count - before).IsEqualTo(expected);
        }

        var batch = capture.Statements[0];

        await Assert.That(batch.DisplayName).IsEqualTo("BATCH INSERT");
        await Assert.That(batch.GetTagItem("db.operation.batch.size")).IsEqualTo(3);
        await Assert.That(capture.Flushes).IsEmpty();
    }

    public enum Container
    {
        Array,
        List,
        Set,
        Queue,
    }

    /// <summary>The identifiers a world's binder bound, in order: the integers up to the number of crates.</summary>
    private static List<int> IdentifiersBound(StatelessWorld world) =>
        world
            .Binder.Calls.Where(call => call.StartsWith("Add<Int32>(", StringComparison.Ordinal))
            .Select(call => int.Parse(call["Add<Int32>(".Length..^1], CultureInfo.InvariantCulture))
            .Where(value => value <= 4)
            .ToList();

    private static List<Crate> CratesWithADepot()
    {
        var crates = StatelessInventory.Crates(3);

        crates[1].StoreAt(9);

        return crates;
    }

    private static IReadOnlyCollection<Crate> As(Container kind, List<Crate> crates) =>
        kind switch
        {
            Container.Array => crates.ToArray(),
            Container.List => crates,
            Container.Set => new HashSet<Crate>(crates),
            _ => new Queue<Crate>(crates),
        };

    /// <summary>The events of a connection that opens, begins a transaction and runs a statement per row in it.</summary>
    private static string Statements(string opening, int rows) =>
        $"{opening}{string.Concat(Enumerable.Repeat($",{InTransaction}", rows))}";

    private static int[] BatchSizes(WriteBatching batching, int rows) =>
        batching == WriteBatching.None ? [] : [rows];
}
