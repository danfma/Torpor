using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Binders.BinderScenario;

namespace Torpor.Samples.Tests.Binders;

/// <summary>
/// A membership change of a loaded owner versioned by a counter increments and checks its version in
/// a guard sent before the rest of the flush (ADR-0024), over the fake database.
/// </summary>
public sealed class CounterOwnerGuardTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingAChildSendsTheGuardThenTheInsertAndAdvancesTheVersion(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder, InsertTag])).IsTrue();
        await Assert
            .That(Writes(scenario)[0].ParameterText)
            .IsEqualTo($"Int32:6 | Guid:{BinderId} | Int32:5");

        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAChildSendsTheGuardThenTheDelete(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(Id(1), "urgent"));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Remove(binder.Tags.Single());
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder, DeleteTag])).IsTrue();
        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClearingTheCollectionSendsTheGuardThenTheDeletes(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRows(
            TagRow(Id(1), "a"),
            [
                [Id(2), "b"],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Clear();
        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([GuardBinder, DeleteTag, DeleteTag]))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAndReAddingTheSameChildSendsTheGuardAloneAsOneStatement(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(Id(1), "urgent"));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var tag = binder.Tags.Single();

        binder.Tags.Remove(tag);
        binder.Tags.Add(tag);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([GuardBinder])).IsTrue();
        await Assert.That(scenario.Database.Batches).IsEqualTo(0);
        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddingAChildAndChangingAColumnSendsTheGuardTheInsertThenTheColumnUpdateWithNoVersion(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        binder.Rename("Renamed");
        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([GuardBinder, InsertTag, UpdateBinderAfterGuard]))
            .IsTrue();

        await Assert
            .That(Writes(scenario)[2].ParameterText)
            .IsEqualTo($"String:Renamed | Guid:{BinderId}");

        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewOwnerWithChildrenSendsNoGuard(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var binder = new Binder(BinderId, "Main");

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        session.Add(binder);
        await session.Flush(api);

        await Assert.That(Written(scenario).Contains(GuardBinder)).IsFalse();
        await Assert.That(Written(scenario).Count).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARemovedOwnerDeletesItsChildrenThenItselfWithNoGuard(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsNoRow(["id", "text", "version"]);
        scenario.Database.ReturnsRow(TagRow(Id(1), "urgent"));
        scenario.Database.ReturnsNoRow(["id", "text"]);

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(2), "new"));
        session.Delete(binder);
        await session.Flush(api);

        await Assert.That(Written(scenario).Contains(GuardBinder)).IsFalse();
        await Assert.That(Written(scenario).Last()).IsEqualTo(DeleteBinder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARenamedChildSendsNoGuard(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(TagRow(Id(1), "urgent"));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Single().Reword("later");
        await session.Flush(api);

        await Assert.That(Written(scenario).Contains(GuardBinder)).IsFalse();
        await Assert.That(binder.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOptedOutCollectionSendsNoGuardAndLeavesTheVersion(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Notes.Add(new Note(Id(1), "audit"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertNote])).IsTrue();
        await Assert.That(binder.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOptedOutCollectionWithAColumnChangeSendsTheOrdinaryCheckedUpdate(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Notes.Add(new Note(Id(1), "audit"));
        binder.Rename("Renamed");
        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([InsertNote, UpdateBinderChecked]))
            .IsTrue();

        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleOwnerFailsBeforeAnyOtherStatementAndARetryAfterTheRowMatchesSendsTheGuardAndTheInsert(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Tags.Add(new Tag(Id(1), "urgent"));
        scenario.Database.AffectsRows(0);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Binder));
        await Assert.That(failure.Identifier).IsEqualTo(BinderId);
        await Assert.That(Written(scenario).SequenceEqual([GuardBinder])).IsTrue();
        await Assert.That(binder.Version).IsEqualTo(5);

        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([GuardBinder, GuardBinder, InsertTag]))
            .IsTrue();

        await Assert.That(binder.Version).IsEqualTo(6);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASecondFlushInTheSameTransactionSendsASecondGuard(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var transaction = await session.Begin(api);

        binder.Tags.Add(new Tag(Id(1), "a"));
        await session.Flush(api);
        binder.Tags.Add(new Tag(Id(2), "b"));
        await session.Flush(api);
        await transaction.Commit(api);

        await Assert.That(Written(scenario).Count(sql => sql == GuardBinder)).IsEqualTo(2);

        await Assert.That(binder.Version).IsEqualTo(7);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheGuardOfARootAndOfAVersionedChildThatOwnsACollectionBothPrecedeEveryInsert(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(SheetRow(Id(1), 2));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;
        var sheet = binder.Sheets.Single();

        binder.Tags.Add(new Tag(Id(2), "urgent"));
        sheet.Marks.Add(new Mark(Id(3), "ink"));
        await session.Flush(api);

        var written = Written(scenario);

        await Assert.That(written.Take(2)).Contains(GuardBinder);
        await Assert.That(written.Take(2)).Contains(GuardSheet);
        await Assert.That(written.Skip(2).Count()).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChangeOnlyInAGrandchildGuardsTheChildAndNotTheRoot(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 5));
        scenario.Database.ReturnsRow(SheetRow(Id(1), 2));

        await using var session = scenario.Factory.OpenSession();
        var binder = (await session.Get<Binder, Guid>(api, BinderId))!;

        binder.Sheets.Single().Marks.Add(new Mark(Id(3), "ink"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([GuardSheet, InsertMark])).IsTrue();
        await Assert.That(binder.Version).IsEqualTo(5);
    }
}
