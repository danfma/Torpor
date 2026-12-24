using System;
using System.Linq;
using System.Threading.Tasks;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>A list that a flush has replaced, or that belongs to another owner.</summary>
public sealed partial class ManyToManyWriteTests
{
    [Test]
    public async Task AReplacedListGivenBackAfterTheFlushReplacesAgain()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,2]"],
                CollectionOrdering.Matching
            );

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task ReadingAReplacedListAfterTheFlushWritesNothing()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        database.Statements.Clear();

        _ = original.Count;
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(database.Statements).IsEmpty();

        // The rows were read after the flush, so they are the ones the database holds.
        article.Replace(original);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task ReadingAListGivenBackLeavesTheCurrentOneAsItWas()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        database.Statements.Clear();

        var current = article.Labels;

        article.Replace(original);
        _ = original.Count;
        article.Replace(current);

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AListReadWhileHeldIsReplacedAgainOnceAnotherOneIsWritten()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();

        var current = article.Labels;

        article.Replace(original);
        _ = original.Count;
        article.Replace(current);
        current.Add(session.Get<Label, int>(3)!);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Flush();

        await Assert.That(database.Statements[0]).IsEqualTo($"{DeleteLinks} [1]");
    }

    [Test]
    public async Task ALinkStillToWriteSurvivesAnotherListBeingWritten()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        original.Add(session.Get<Label, int>(3)!);
        session.Flush();

        var evicted = session.Get<Label, int>(4)!;

        original.Add(evicted);
        session.Evict(evicted);
        article.Replace([]);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Flush();

        await Assert.That(database.Statements).Contains($"{InsertLink} [1,4]");
    }

    [Test]
    public async Task AFlushThatWritesNoLinkLeavesTheOtherListsAsTheyWere()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        _ = original.Count;

        var added = session.Get<Label, int>(3)!;

        article.Labels.Add(added);
        article.Labels.Remove(added);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    [Arguments("delete")]
    [Arguments("evict")]
    [Arguments("clear")]
    [Arguments("another session")]
    public async Task ADetachedListAssignedToASavedOwnerReplacesItsLinks(string forgotten)
    {
        var database = new JoinDatabase((1, 2));

        using var first = database.Open();
        using var second = database.Open();

        var article = first.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;

        var session = forgotten == "another session" ? second : first;

        switch (forgotten)
        {
            case "delete":
                first.Delete(article);
                first.Flush();

                break;
            case "evict":
                first.Evict(article);

                break;
            case "clear":
                first.Clear();

                break;
            default:
                first.Dispose();

                break;
        }

        article.Replace([]);
        session.Add(article);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,2]"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments("flush")]
    [Arguments("delete")]
    [Arguments("evict")]
    [Arguments("clear")]
    public async Task AReplacedListStaysReplacedThroughAPromotionFromReadOnly(string then)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([]);
        session.Flush();
        session.SetReadOnly(article, true);
        article.Replace(original);
        session.SetReadOnly(article, false);
        article.Replace([]);

        switch (then)
        {
            case "delete":
                session.Delete(article);
                session.Flush();
                session.Add(article);

                break;
            case "evict":
                session.Evict(article);
                session.Add(article);

                break;
            case "clear":
                session.Clear();
                session.Add(article);

                break;
        }

        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Flush();

        await Assert.That(database.Statements).Contains($"{InsertLink} [1,2]");
    }

    [Test]
    public async Task AListGivenBackThroughAPromotionLeavesItsReplacementToBeWrittenAgain()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();

        var replacement = article.Labels;

        session.SetReadOnly(article, true);
        article.Replace(original);
        session.SetReadOnly(article, false);
        article.Replace(replacement);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,2]"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AListReadBeforeItsOwnerWasForgottenIsWrittenWhenAddedBack(bool cleared)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([]);

        if (cleared)
        {
            session.Clear();
        }
        else
        {
            session.Evict(article);
        }

        article.Replace(original);
        session.Add(article);
        session.Flush();

        await Assert.That(database.Statements).Contains($"{InsertLink} [1,2]");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AListReadBeforeItsOwnerWasDeletedIsWrittenWhenAddedBack(bool flushedInBetween)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([]);

        if (flushedInBetween)
        {
            session.Flush();
        }

        session.Delete(article);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);
        session.Add(article);
        session.Flush();

        await Assert.That(database.Statements).Contains($"{InsertLink} [1,2]");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReadingAnUnreadListThatWasGivenBackWritesNothing(bool flushedInBetween)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        database.Statements.Clear();
        article.Replace(original);

        if (flushedInBetween)
        {
            session.Flush();
        }

        _ = original.Count;

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DeletingAnOwnerThatHoldsTheListOfAnotherIsRefused(bool detached)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var first = session.Get<Article, int>(1)!;
        var second = session.Get<Article, int>(3)!;

        first.Replace(second.Labels);

        // A detached list is still the list of its owner.
        if (detached)
        {
            session.Evict(second);
        }

        session.Delete(first);

        var refusal = Assert.Throws<InvalidOperationException>(() => session.Flush());

        await Assert.That(refusal!.Message).Contains("is the collection of another");

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task EvictingAnOwnerThatHoldsTheListOfAnotherLeavesThatListUsable()
    {
        var database = new JoinDatabase((3, 2));

        using var session = database.Open();

        var first = session.Get<Article, int>(1)!;
        var second = session.Get<Article, int>(3)!;
        var borrowed = second.Labels;

        first.Replace(borrowed);
        session.Evict(first);

        await Assert.That(borrowed.Select(label => label.Id)).Contains(2);
    }
}
