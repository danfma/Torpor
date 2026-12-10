using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Ledgers.LedgerScenario;

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>
/// A collection that owns its key column (ADR-0019, Decisions 3 to 5) over the fake database: the
/// child's INSERT carries the owner's key, nothing ever updates it, removal deletes, and a child
/// cannot change its owner or exist without one.
/// </summary>
public sealed class KeyOwningCollectionTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewParentAndItsNewChildrenInsertParentFirstAndTheChildrenCarryTheKey(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var ledger = new Ledger(LedgerId, "Main");

        // The children are added to the session before their parent, in reverse order.
        var second = new Posting(Id(2), "rent");
        var first = new Posting(Id(1), "salary");

        session.Add(second);
        session.Add(first);
        ledger.Post(first);
        ledger.Post(second);
        session.Add(ledger);
        await session.Flush(api);

        await Assert
            .That(Written(scenario).SequenceEqual([InsertLedger, InsertPosting, InsertPosting]))
            .IsTrue();

        var inserts = Writes(scenario);

        await Assert.That(inserts[1].ParameterText).EndsWith($"Guid:{LedgerId}");
        await Assert.That(inserts[2].ParameterText).EndsWith($"Guid:{LedgerId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildAddedToALoadedParentsUnloadedCollectionInsertsWithTheKeyAndLoadsNothing(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        await using var session = scenario.Factory.OpenSession();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        ledger!.Post(new Posting(Id(1), "salary"));
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertPosting])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).EndsWith($"Guid:{LedgerId}");
        await Assert.That(Sent(scenario)).DoesNotContain(SelectPostingsOfLedger);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAChildSendsOneDeleteAndNeverNullsTheKey(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        scenario.Database.ReturnsRows(
            PostingRow(Id(1), "salary"),
            [
                [Id(2), "rent"],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, ledger!.Postings);
        ledger.Withdraw(ledger.PostingList.First());
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeletePosting])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{Id(1)}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClearingTheCollectionDeletesEveryChild(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        scenario.Database.ReturnsRows(
            PostingRow(Id(1), "salary"),
            [
                [Id(2), "rent"],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, ledger!.Postings);
        ledger.Clear();
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeletePosting, DeletePosting])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingTheParentLoadsItsChildrenDeletesThemThenTheParent(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        scenario.Database.ReturnsRows(
            PostingRow(Id(1), "salary"),
            [
                [Id(2), "rent"],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        session.Delete(ledger!);
        await session.Flush(api);

        await Assert.That(Sent(scenario)).Contains(SelectPostingsOfLedger);

        await Assert
            .That(Written(scenario).SequenceEqual([DeletePosting, DeletePosting, DeleteLedger]))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildAddedToTheSessionAloneFailsTheFlushBeforeAnyCommandAndLeavesTheSessionUsable(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var ledger = new Ledger(LedgerId, "Main");
        var posting = new Posting(Id(1), "salary");

        session.Add(ledger);
        session.Add(posting);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("'Posting'");
        await Assert.That(failure.Message).Contains(Id(1).ToString());
        await Assert.That(failure.Message).Contains("Ledger._postings");
        await Assert.That(failure.Message).Contains("ledger_id");
        await Assert.That(failure.Message).Contains("add it to its owner's collection");
        await Assert.That(scenario.Database.Commands).IsEmpty();

        ledger.Post(posting);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([InsertLedger, InsertPosting])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APostingRenamedSendsAnUpdateWithoutTheKey(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));

        await using var session = scenario.Factory.OpenSession();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, ledger!.Postings);
        ledger.PostingList.Single().Reword("pay");
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([UpdatePosting])).IsTrue();

        await Assert
            .That(Writes(scenario)[0].ParameterText)
            .IsEqualTo($"String:pay | Guid:{Id(1)}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushKeepsTheChildsInsertPendingAndTheRetryBindsTheOwnersKey(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var ledger = new Ledger(LedgerId, "Main");

        ledger.Post(new Posting(Id(1), "salary"));
        session.Add(ledger);
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await session.Flush(api);

        var postings = Writes(scenario).Where(command => command.Sql == InsertPosting).ToList();

        await Assert.That(postings).Count().IsEqualTo(1);
        await Assert.That(postings[0].ParameterText).EndsWith($"Guid:{LedgerId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MovingALoadedChildToAnotherParentIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(KeyedPostingRow(Id(1), "salary", LedgerId));

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, main!.Postings);

        var posting = main.PostingList.Single();

        // Main's collection stays unmodified: only the owner check can refuse this.
        other!.Post(posting);

        var commands = scenario.Database.Commands.Count;

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
        await Assert.That(failure.Message).Contains(LedgerId.ToString());
        await Assert.That(failure.Message).Contains(OtherLedgerId.ToString());
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MovingALoadedChildWhoseOldCollectionWasModifiedIsRefusedAsADeletedMember(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(KeyedPostingRow(Id(1), "salary", LedgerId));

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, main!.Postings);

        var posting = main.PostingList.Single();

        main.Withdraw(posting);
        other!.Post(posting);

        var commands = scenario.Database.Commands.Count;

        // The old owner is visited first and deletes its orphan: the other collection holds a deleted member.
        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert
            .That(failure!.Message)
            .Contains("that the session deleted is still in the collection");

        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MovingALoadedChildToAParentVisitedBeforeItsOwnerIsRefusedAsAMove(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(KeyedPostingRow(Id(1), "salary", LedgerId));

        await using var session = scenario.Factory.OpenSession();
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);
        var main = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, main!.Postings);

        var posting = main.PostingList.Single();

        main.Withdraw(posting);
        other!.Post(posting);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
        await Assert.That(failure.Message).Contains(LedgerId.ToString());
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterARefusedDeleteTheParentStaysRemovedAndARetryDeletesOnlyItsOwnChildren(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));

        scenario.Database.ReturnsRows(
            KeyedPostingRow(Id(1), "salary", LedgerId),
            [
                [Id(2), "rent", OtherLedgerId],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, main!.Postings);

        var stranger = other!.PostingList.Single();

        main.Post(stranger);
        session.Delete(main);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(Written(scenario)).IsEmpty();
        await Assert.That(await session.Get<Ledger, Guid>(api, LedgerId)).IsNull();

        main.Withdraw(stranger);
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeletePosting, DeleteLedger])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).IsEqualTo($"Guid:{Id(1)}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewChildInTwoCollectionsIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var main = new Ledger(LedgerId, "Main");
        var other = new Ledger(OtherLedgerId, "Other");
        var posting = new Posting(Id(1), "salary");

        main.Post(posting);
        other.Post(posting);
        session.Add(main);
        session.Add(other);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("already in the collection");
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildLoadedByAQueryThenReturnedByItsParentsLoadCanBeRemoved(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, ledger!.Postings);

        await Assert.That(ledger.PostingList.Single()).IsSameReferenceAs(listed.Single());

        ledger.Withdraw(listed.Single());
        await session.Flush(api);

        await Assert.That(Written(scenario).SequenceEqual([DeletePosting])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueriedChildAddedToAnUnloadedCollectionIsRefusedAskingToInitializeFirst(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var ledger = await session.Get<Ledger, Guid>(api, LedgerId);

        ledger!.Post(listed.Single());

        var commands = scenario.Database.Commands.Count;

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("Initialize the collection first");
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchedLoadSelectsTheKeyLastStitchesByItAndLinksEachChild(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));

        scenario.Database.ReturnsRows(
            KeyedPostingRow(Id(1), "salary", LedgerId),
            [
                [Id(2), "rent", OtherLedgerId],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, main!.Postings);

        await Assert.That(Sent(scenario)).Contains(SelectPostingsOfLedgers);

        await Assert
            .That(main.PostingList.Select(posting => posting.Id).SequenceEqual([Id(1)]))
            .IsTrue();

        await Assert
            .That(other!.PostingList.Select(posting => posting.Id).SequenceEqual([Id(2)]))
            .IsTrue();

        // Linked by the load: adding main's child to the other ledger is a move, not an unknown owner.
        other.Post(main.PostingList.Single());

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchedLoadThatFailsLeavesNoLink(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        scenario.Database.FailsCommand();

        await Assert
            .That(async () => await session.Initialize(api, main!.Postings))
            .Throws<InvalidOperationException>();

        // No link was written: the child's owner is still unknown, not main.
        other!.Post(listed.Single());

        var unknown = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(unknown!.Message).Contains("Initialize the collection first");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildLoadedByAQueryThenReturnedByABatchedLoadIsLinkedToItsOwner(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(KeyedPostingRow(Id(1), "salary", LedgerId));

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, main!.Postings);

        other!.Post(listed.Single());

        var moved = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(moved!.Message).Contains("cannot move");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFetchedCollectionStitchesByTheTrailingKeyAndLinksEachChild(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRows(
            LedgerRow(LedgerId, "Main"),
            [
                [OtherLedgerId, "Other"],
            ]
        );

        scenario.Database.ReturnsRows(
            KeyedPostingRow(Id(1), "salary", OtherLedgerId),
            [
                [Id(2), "rent", LedgerId],
                [Id(3), "tax", OtherLedgerId],
            ]
        );

        await using var session = scenario.Factory.OpenSession();
        var criteria = session.Query<Ledger>().Fetch(LedgerAssociations.Postings);
        var ledgers = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();
        var main = ledgers.Single(ledger => ledger.Id == LedgerId);
        var other = ledgers.Single(ledger => ledger.Id == OtherLedgerId);

        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectPostingsOfLedgers);

        await Assert
            .That(main.PostingList.Select(posting => posting.Id).SequenceEqual([Id(2)]))
            .IsTrue();

        await Assert
            .That(other.PostingList.Select(posting => posting.Id).SequenceEqual([Id(1), Id(3)]))
            .IsTrue();

        other.Post(main.PostingList.Single());

        var moved = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(moved!.Message).Contains("cannot move");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentWhoseInitializedBagHoldsAnotherParentsChildDeletesNothing(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(KeyedPostingRow(Id(1), "salary", OtherLedgerId));

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var other = await session.Get<Ledger, Guid>(api, OtherLedgerId);

        await session.Initialize(api, other!.Postings);
        await session.Initialize(api, main!.Postings);

        main.Post(other.PostingList.Single());
        session.Delete(main);

        var commands = scenario.Database.Commands.Count;

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
        await Assert.That(scenario.Database.Commands.Count).IsEqualTo(commands);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAParentWhoseUnloadedBagQueuedAQueriedChildDeletesNothing(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsNoRow(["id", "memo"]);

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);

        main!.Post(listed.Single());
        session.Delete(main);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AQueriedChildAddedToAnInitializedBagIsRefusedAsAMoveNotAsAnUnknownOwner(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsNoRow(["id", "memo"]);

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Posting>();
        var listed = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, main!.Postings);
        main.Post(listed.Single());

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("cannot move");
        await Assert.That(failure.Message).DoesNotContain("Initialize the collection first");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewChildThatWasLinkedByAFailedFlushCanBeMovedBeforeAnythingIsWritten(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var main = new Ledger(LedgerId, "Main");
        var other = new Ledger(OtherLedgerId, "Other");
        var posting = new Posting(Id(1), "salary");

        main.Post(posting);
        session.Add(main);
        session.Add(other);
        scenario.Database.FailsCommand(successes: 2);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        main.Withdraw(posting);
        other.Post(posting);
        await session.Flush(api);

        var inserted = Writes(scenario).Last(command => command.Sql == InsertPosting);

        await Assert.That(inserted.ParameterText).EndsWith($"Guid:{OtherLedgerId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewChildRemovedFromItsCollectionAfterAFailedFlushIsNotInsertedUnderTheOldOwner(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var main = new Ledger(LedgerId, "Main");
        var posting = new Posting(Id(1), "salary");

        main.Post(posting);
        session.Add(main);
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        main.Withdraw(posting);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("add it to its owner's collection");

        await Assert
            .That(Writes(scenario).Count(command => command.Sql == InsertPosting))
            .IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACorrectedMoveOfANewChildFlushesAfterTheRefusal(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var main = new Ledger(LedgerId, "Main");
        var other = new Ledger(OtherLedgerId, "Other");
        var posting = new Posting(Id(1), "salary");

        main.Post(posting);
        other.Post(posting);
        session.Add(main);
        session.Add(other);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        other.Withdraw(posting);
        await session.Flush(api);

        var inserted = Writes(scenario).Single(command => command.Sql == InsertPosting);

        await Assert.That(inserted.ParameterText).EndsWith($"Guid:{LedgerId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnseenChildDeletedByIdentifierThatAffectsNoRowThrows(SessionApi api)
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();

        session.Delete(new Posting(Id(1), "never loaded"));
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOrphanDeleteThatAffectsNoRowThrows(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);

        await session.Initialize(api, main!.Postings);
        main.Clear();
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACascadeDeleteThatAffectsNoRowThrows(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(PostingRow(Id(1), "salary"));

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);

        session.Delete(main!);
        scenario.Database.AffectsRows(0);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Posting));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnseenDeleteReturnedToNewAndPutInAnotherParentsBagIsNotDeletedByItsCascade(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsNoRow(["id", "memo"]);

        await using var session = scenario.Factory.OpenSession();
        var main = await session.Get<Ledger, Guid>(api, LedgerId);
        var posting = new Posting(Id(1), "never loaded");

        session.Delete(posting);
        session.Add(posting);
        main!.Post(posting);
        session.Delete(main);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert
            .That(failure!.Message)
            .Contains("deleted by its identifier without being loaded");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewChildInTheBagOfARemovedParentAndOfALiveOneIsRefused(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsNoRow(["id", "memo", "ledger_id"]);

        await using var session = scenario.Factory.OpenSession();
        var removed = await session.Get<Ledger, Guid>(api, LedgerId);
        var live = await session.Get<Ledger, Guid>(api, OtherLedgerId);
        var posting = new Posting(Id(1), "salary");

        await session.Initialize(api, removed!.Postings);
        removed.Post(posting);
        live!.Post(posting);
        session.Delete(removed);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("already in the collection");
        await Assert.That(Written(scenario).Contains(InsertPosting)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewChildInTheBagOfALiveParentAndOfALaterRemovedOneIsRefused(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(LedgerRow(OtherLedgerId, "Other"));
        scenario.Database.ReturnsRow(LedgerRow(LedgerId, "Main"));
        scenario.Database.ReturnsNoRow(["id", "memo", "ledger_id"]);

        await using var session = scenario.Factory.OpenSession();
        var live = await session.Get<Ledger, Guid>(api, OtherLedgerId);
        var removed = await session.Get<Ledger, Guid>(api, LedgerId);
        var posting = new Posting(Id(1), "salary");

        await session.Initialize(api, removed!.Postings);
        removed.Post(posting);
        live!.Post(posting);
        session.Delete(removed);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("already in the collection");
        await Assert.That(Written(scenario).Contains(InsertPosting)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnseenDeleteReturnedToNewAndPutInAForgottenParentsBagIsNotDeletedByIt(
        SessionApi api
    )
    {
        var scenario = Open();

        await using var session = scenario.Factory.OpenSession();
        var parent = new Ledger(LedgerId, "Main");
        var posting = new Posting(Id(1), "never loaded");

        session.Delete(posting);
        session.Add(posting);
        session.Add(parent);
        parent.Post(posting);

        var failure = await Assert
            .That(async () =>
            {
                session.Delete(parent);
                await session.Flush(api);
            })
            .Throws<InvalidOperationException>();

        await Assert
            .That(failure!.Message)
            .Contains("deleted by its identifier without being loaded");

        await Assert.That(Written(scenario)).IsEmpty();
    }

    private static List<string> Sent(SessionScenario scenario) =>
        [.. scenario.Database.Commands.Select(command => command.Sql)];

    private static List<string> Written(SessionScenario scenario) =>
        [.. Sent(scenario).Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal))];

    private static List<ExecutedCommand> Writes(SessionScenario scenario) =>
        [
            .. scenario.Database.Commands.Where(command =>
                !command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
            ),
        ];
}
