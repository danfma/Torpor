using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The mode of reads inside a transaction and of locked reads (ADR-0032, Decisions 3, 5 and 6), of a
/// single owner's lazy collection load (Decision 4), and of an entry a flush is writing.
/// </summary>
public sealed class ReadOnlyReadsTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueryInATransactionReadsReadOnlyAndANativeQueryThereOfTheSameRowsPromotes(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var listed = await session.Query<Folio>().List(api);

        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();

        session.DefaultReadOnly = false;

        var native = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>()
            .List(api);

        await Assert.That(native).IsEquivalentTo(listed, CollectionOrdering.Matching);
        await Assert.That(native.Any(session.IsReadOnly)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeQueryInATransactionReadsReadOnlyAndAQueryThereOfTheSameRowsPromotes(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var native = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>()
            .List(api);

        await Assert.That(native.All(session.IsReadOnly)).IsTrue();

        session.DefaultReadOnly = false;

        var listed = await session.Query<Folio>().List(api);

        await Assert.That(listed).IsEquivalentTo(native, CollectionOrdering.Matching);
        await Assert.That(listed.Any(session.IsReadOnly)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedQueryUnderTheReadOnlyDefaultLocksItsRowsAndReadsThemReadOnly(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var listed = await session.Query<Folio>().SetLockMode(LockMode.Upgrade).List(api);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    public async Task EveryRowLockOfAReadOnlyInstanceIsAllowedAndWritesNothing(
        SessionApi api,
        LockMode lockMode,
        string clause
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = (await session.Get<Folio, int>(api, 1))!;

        await session.Lock(api, folio, lockMode);

        await Assert.That(world.Texts[^1]).EndsWith(clause);
        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
    }

    [Test]
    public async Task ALazyLoadOfOneOwnersCollectionUnderTheReadOnlyDefaultReadsItsMembersReadOnly()
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1).WithLeaf(11, 1);
        await using var session = world.Factory.OpenSession();
        var folio = session.Get<Folio, int>(1)!;

        session.DefaultReadOnly = true;

        // The first read of the bag loads it, for this one owner: no other owner to batch with.
        var leaves = folio.Leaves.ToList();

        await Assert.That(leaves).Count().IsEqualTo(2);
        await Assert.That(leaves.All(session.IsReadOnly)).IsTrue();
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheModeOfAnEntryAFlushIsWritingCannotBeChanged(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();
        var folio = (await session.Get<Folio, int>(api, 1))!;
        Exception? refusal = null;

        world.Driver.AffectedFor = _ =>
        {
            try
            {
                session.SetReadOnly(folio, true);
            }
            catch (InvalidOperationException exception)
            {
                refusal = exception;
            }

            return 1;
        };
        folio.Title = "changed";
        await session.Flush(api);

        await Assert.That(refusal).IsNotNull();
        await Assert.That(refusal!.Message).Contains("change the read-only mode of");
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
    }
}
