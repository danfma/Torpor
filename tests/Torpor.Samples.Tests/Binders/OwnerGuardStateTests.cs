using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Binders.BinderScenario;

namespace Torpor.Samples.Tests.Binders;

/// <summary>
/// Which owners the guard of ADR-0024 reaches and which it leaves alone, what it does to the state of
/// the session (pending writes, dirty checking, a failed flush), over the fake database.
/// </summary>
public sealed class OwnerGuardStateTests
{
    private const string DeleteSheet =
        "DELETE FROM \"sheets\" WHERE \"id\" = $1 AND \"version\" = $2";

    private const string GuardCabinet =
        "UPDATE \"cabinets\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3 AND \"tenant_id\" = $4";

    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedOwnerSendsNoGuardForAMembershipChange(SessionApi api)
    {
        var scenario = LedgerScenario.Open();

        scenario.Database.ReturnsRow(LedgerScenario.LedgerRow(LedgerScenario.LedgerId, "Main"));

        await using var session = scenario.Factory.OpenSession();
        var ledger = (await session.Get<Ledger, Guid>(api, LedgerScenario.LedgerId))!;

        ledger.Post(new Posting(LedgerScenario.Id(1), "salary"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([LedgerScenario.InsertPosting])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOptOutOnAnUnversionedOwnersCollectionIsAcceptedAndSendsNoGuard(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(register: catalog =>
        {
            catalog.Add<ShelfPersistence, Shelf, Guid, ShelfSnapshot>();
            catalog.Add<PamphletPersistence, Pamphlet, Guid, PamphletSnapshot>();
        });

        scenario.Database.ReturnsRow([("id", BinderId)]);

        await using var session = scenario.Factory.OpenSession();
        var shelf = (await session.Get<Shelf, Guid>(api, BinderId))!;

        shelf.Items.Add(new Pamphlet(Id(1), "leaflet"));
        await session.Flush(api);

        await Assert.That(Written(scenario).Count).IsEqualTo(1);
        await Assert.That(Written(scenario)[0]).StartsWith("INSERT INTO \"pamphlets\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantOwnersGuardCarriesTheTenant(SessionApi api)
    {
        var scenario = new SessionScenario(register: catalog =>
        {
            catalog.Add<CabinetPersistence, Cabinet, Guid, CabinetSnapshot>();
            catalog.Add<DrawerPersistence, Drawer, Guid, DrawerSnapshot>();
        });

        scenario.Database.ReturnsRow([("id", BinderId), ("tenant_id", Tenant), ("version", 2)]);

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var cabinet = (await session.Get<Cabinet, Guid>(api, BinderId))!;

        cabinet.Drawers.Add(new Drawer(Id(1)));
        await session.Flush(api);

        var writes = Writes(scenario);

        await Assert.That(writes[0].Sql).IsEqualTo(GuardCabinet);
        await Assert.That(writes[0].ParameterText).EndsWith($"Guid:{Tenant}");
        await Assert.That(cabinet.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OnlyTheOwnerWhoseCollectionChangedIsGuarded(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(BinderRow(OtherBinderId, 7));

        await using var session = scenario.Factory.OpenSession();
        var first = (await session.Get<Binder, Guid>(api, BinderId))!;
        var second = (await session.Get<Binder, Guid>(api, OtherBinderId))!;

        first.Tags.Add(new Tag(Id(1), "urgent"));
        await session.Flush(api);

        await Assert.That(Written(scenario).Count(sql => sql == GuardBinder)).IsEqualTo(1);
        await Assert.That(first.Version).IsEqualTo(6);
        await Assert.That(second.Version).IsEqualTo(7);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerWithTwoChangedCollectionsIsGuardedOnce(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        binder.Notes.Add(new Note(Id(2), "audit"));
        await session.Flush(api);

        await Assert.That(Written(scenario).Count(sql => sql == GuardBinder)).IsEqualTo(1);
        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionedChildDeletedAsAnOrphanIsNeverGuardedNorStale(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(SheetRow(Id(1), 2));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var sheet = binder.Sheets.Single();

        scenario.Database.ReturnsNoRow(["id", "text"]);
        sheet.Marks.Add(new Mark(Id(3), "ink"));
        binder.Sheets.Remove(sheet);
        await session.Flush(api);

        var written = Written(scenario);

        await Assert.That(written.Contains(GuardSheet)).IsFalse();
        await Assert.That(written.Contains(DeleteSheet)).IsTrue();
        await Assert.That(written[0]).IsEqualTo(GuardBinder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGuardThatWentStaleIsDroppedWhenTheOwnerIsThenDeleted(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        scenario.Database.ReturnsNoRow(["id", "text", "version"]);
        scenario.Database.ReturnsNoRow(["id", "text"]);
        scenario.Database.ReturnsNoRow(["id", "text"]);
        session.Delete(binder);
        await session.Flush(api);

        await Assert.That(Written(scenario).Count(sql => sql == GuardBinder)).IsEqualTo(1);
        await Assert.That(Written(scenario).Last()).IsEqualTo(DeleteBinder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailureAfterTheGuardRollsBackKeepsTheOldVersionAndARetrySendsTheGuardAgain(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(binder.Version).IsEqualTo(5);
        await Assert.That(scenario.Database.Events).Contains("rollback");

        // Nothing is left flagged: the bag is still modified, so it is dirty and the next flush's pass makes the guard due again.
        await Assert.That(session.IsDirty()).IsTrue();

        await session.Flush(api);

        await Assert.That(Written(scenario).Count(sql => sql == GuardBinder)).IsEqualTo(2);
        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMembershipChangeIsPendingUntilAFlushSettlesItAndTheNextFlushSendsNothing(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        await session.Flush(api);

        var sent = scenario.Database.Commands.Count;

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(sent);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleGuardInAnExplicitTransactionMakesItRollbackOnlyAndSendsNothingElse(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder])).IsTrue();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>();

        await Assert.That(binder.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleGuardInASuppliedTransactionDiscardsTheSession(SessionApi api)
    {
        var scenario = Open();
        var (connection, transaction) = SuppliedSessionOpeningTests.Application(scenario.Database);

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder])).IsTrue();

        await Assert
            .That(async () => await session.Get<Binder, Guid>(api, BinderId))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueuedMemberOnAnUninitializedBagIsDirtyAndGuardedAlike(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        await Assert.That(session.IsDirty()).IsFalse();

        binder.Tags.Add(new Tag(Id(1), "urgent"));

        await Assert.That(session.IsDirty()).IsTrue();

        await session.Flush(api);

        await Assert.That(Written(scenario).First()).IsEqualTo(GuardBinder);
    }

    [Test]
    public async Task AutoFlushBeforeAnAsyncQuerySendsTheGuard()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.GetAsync<Binder, Guid>(BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.ReturnsNoRow(["id", "name", "stamp", "version"]);

        _ = await session.Query<Binder>().ListAsync();

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder, InsertTag])).IsTrue();
    }

    [Test]
    public async Task AutoFlushBeforeAQuerySendsTheGuard()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        using var session = scenario.Factory.OpenSession();
        var binder = session.Get<Binder, Guid>(BinderId)!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.ReturnsNoRow(["id", "name", "stamp", "version"]);

        _ = session.Query<Binder>().List();

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder, InsertTag])).IsTrue();
    }

    [Test]
    public async Task AMembershipChangeOfAVersionedOwnerIsDirtyEvenWhenItWritesNoChildRow()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(Id(1), "urgent"));

        using var session = scenario.Factory.OpenSession();
        var binder = session.Get<Binder, Guid>(BinderId)!;
        var tag = binder.Tags.Single();

        await Assert.That(session.IsDirty()).IsFalse();

        binder.Tags.Remove(tag);
        binder.Tags.Add(tag);

        var sent = scenario.Database.Commands.Count;

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(sent);
    }

    [Test]
    public async Task AnOptedOutCollectionAndAnUnversionedOwnerStayCleanWhenNoChildRowIsWritten()
    {
        var optedOut = Open();

        optedOut.Database.ReturnsRow(BinderRow(BinderId, 5));
        optedOut.Database.ReturnsRow(TagRow(Id(1), "urgent"));

        using var first = optedOut.Factory.OpenSession();
        var binder = first.Get<Binder, Guid>(BinderId)!;

        var note = binder.Notes.Single();

        binder.Notes.Remove(note);
        binder.Notes.Add(note);

        await Assert.That(first.IsDirty()).IsFalse();

        var unversioned = LedgerScenario.Open();

        unversioned.Database.ReturnsRow(LedgerScenario.LedgerRow(LedgerScenario.LedgerId, "Main"));
        unversioned.Database.ReturnsRow(LedgerScenario.PostingRow(LedgerScenario.Id(1), "salary"));

        using var second = unversioned.Factory.OpenSession();
        var ledger = second.Get<Ledger, Guid>(LedgerScenario.LedgerId)!;
        var posting = ledger.Postings.Single();

        ledger.Withdraw(posting);
        ledger.Post(posting);

        await Assert.That(second.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberQueuedOnAVersionedOwnersUnloadedBagLeavesOwnerCleanAndSendsNoGuard(
        SessionApi api
    )
    {
        var scenario = Open();
        var tagId = Id(1);

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(tagId, "urgent"));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var tag = (await session.Get<Tag, Guid>(api, tagId))!;

        binder.Tags.Add(tag);
        session.Evict(tag);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();
        await Assert.That(binder.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingALoadedMemberKeepsVersionedOwnerDirtyWhenADuplicateOfAnUnwrittenMemberWasAddedAfterPromotion(
        SessionApi api
    )
    {
        var scenario = Open();
        var tagId = Id(1);

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(tagId, "urgent"));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var tag = (await session.Get<Tag, Guid>(api, tagId))!;
        var unwritten = new Tag(Id(2), "unwritten");

        session.SetReadOnly(binder, true);
        binder.Tags.Add(unwritten);
        session.SetReadOnly(binder, false);
        binder.Tags.Add(unwritten);
        binder.Tags.Add(tag);
        session.Evict(tag);

        await Assert.That(session.IsDirty()).IsTrue();
    }
}
