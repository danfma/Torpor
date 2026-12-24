using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>Promotions, evictions and owners that come back (ADR-0035, Decision 2).</summary>
public sealed partial class ManyToManyWriteTests
{
    // Each change that undoes what was done while read-only voids it, so the next one is written.
    [Test]
    public async Task ALinkPutBackAfterAPromotionCanBeRemovedAgain()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var two = article.Labels[0];

        session.SetReadOnly(article, true);
        article.Labels.RemoveAt(0);
        session.SetReadOnly(article, false);

        article.Labels.Add(two);
        session.Flush();
        article.Labels.Remove(two);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{DeleteLink} [1,2]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ALinkDroppedAfterAPromotionCanBeAddedAgain()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        _ = article.Labels.Count;
        session.SetReadOnly(article, true);
        article.Labels.Add(four);
        session.SetReadOnly(article, false);

        article.Labels.Remove(four);
        session.Flush();
        article.Labels.Add(four);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,4]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnEvictionAfterAPromotionLeavesAnUnloadedCollectionReadable()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        session.SetReadOnly(article, true);
        article.Labels.Add(four);
        session.SetReadOnly(article, false);
        session.Evict(four);

        await Assert.That(article.Labels.Count).IsEqualTo(1);
    }

    [Test]
    public async Task TheReadOnlyModeCannotChangeWhileItsLinksAreWritten()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(new Label(7));

        database.RowsOf = _ =>
        {
            session.SetReadOnly(article, true);

            return 1;
        };

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read-only mode");
    }

    [Test]
    public async Task ANullMemberIsDirtyWithoutThrowing()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(null!);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ALinkTakenOutAndPutBackBeforeTheFlushIsWritten(bool cleared)
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        _ = article.Labels.Count;
        session.SetReadOnly(article, true);
        article.Labels.Add(four);
        session.SetReadOnly(article, false);

        if (cleared)
        {
            article.Labels.Clear();
        }
        else
        {
            article.Labels.Remove(four);
        }

        article.Labels.Add(four);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,4]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ALinkPutBackAndTakenOutBeforeTheFlushIsDeleted()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var two = article.Labels[0];

        session.SetReadOnly(article, true);
        article.Labels.Remove(two);
        session.SetReadOnly(article, false);
        article.Labels.Add(two);
        article.Labels.Remove(two);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{DeleteLink} [1,2]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnUntrackedLinkDroppedAfterAPromotionCanBeAddedAgain()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var untracked = new Label(7);

        _ = article.Labels.Count;
        session.SetReadOnly(article, true);
        article.Labels.Add(untracked);
        session.SetReadOnly(article, false);

        article.Labels.Remove(untracked);
        session.Flush();
        article.Labels.Add(untracked);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,7]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ADeletedOwnerAddedAgainLinksItsMembersAgain()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        _ = article.Labels.Count;
        session.Delete(article);
        session.Flush();
        session.Add(article);
        session.Flush();

        await Assert.That(database.Statements[^1]).IsEqualTo($"{InsertLink} [1,2]");
    }

    [Test]
    public async Task ANullMemberOfALoadedCollectionIsDirtyWithoutThrowing()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        _ = article.Labels.Count;
        article.Labels.Add(null!);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ANewTargetEvictedFromACarriedOverCollectionTakesItsLinkWithIt()
    {
        var database = new JoinDatabase();

        using var first = database.Open();
        using var second = database.Open();

        var article = first.Get<Article, int>(1)!;
        var added = new Label(7);

        article.Labels.Add(added);
        first.Evict(article);

        second.Add(article);
        second.Add(added);
        second.Evict(added);
        second.Flush();

        await Assert
            .That(database.Statements)
            .DoesNotContain(static statement =>
                statement.StartsWith(InsertLink, StringComparison.Ordinal)
            );
    }

    [Test]
    public async Task ANullAddedToAnUnloadedCollectionDoesNotBreakItsLoad()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(null!);

        await Assert.That(article.Labels.Count).IsEqualTo(2);
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
    }

    // Nothing is written for what was added while read-only, a null included.
    [Test]
    public async Task ANullAddedWhileReadOnlyIsNotWrittenAfterThePromotion()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var other = session.Get<Article, int>(2)!;
        var four = session.Get<Label, int>(4)!;

        session.SetReadOnly(article, true);
        article.Labels.Add(null!);
        session.SetReadOnly(article, false);
        other.Labels.Add(four);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [2,4]"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ATargetEvictedBeforeThePromotionCanBeLinkedAfterIt(bool loadedFirst)
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        session.SetReadOnly(article, true);

        var four = session.Get<Label, int>(4)!;

        article.Labels.Add(four);
        session.Evict(four);
        session.SetReadOnly(article, false);

        if (loadedFirst)
        {
            _ = article.Labels.Count;
        }

        article.Labels.Add(session.Get<Label, int>(4)!);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,4]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnOwnerCannotBeEvictedWhileItsLinksAreWritten()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(new Label(7));

        database.RowsOf = _ =>
        {
            session.Evict(article);

            return 1;
        };

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
    }

    // The session does not edit the lists that held a deleted target: its row's links go with it
    // only if the database cascades, and unlinking it afterwards finds no row.
    [Test]
    public async Task UnlinkingATargetTheDatabaseAlreadyUnlinkedIsStale()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var two = article.Labels[0];

        session.Delete(two);
        session.Flush();

        database.RowsOf = static _ => 0;
        article.Labels.Remove(two);

        await Assert.That(() => session.Flush()).Throws<StaleObjectStateException>();
    }
}
