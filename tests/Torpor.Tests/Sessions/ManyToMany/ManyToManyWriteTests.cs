using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>Writing the join table of a many-to-many collection (ADR-0035, Slice 3).</summary>
public sealed class ManyToManyWriteTests
{
    private const string InsertLink =
        """INSERT INTO "article_labels" ("article_id", "label_id") VALUES ($1, $2)""";

    private const string DeleteLink =
        """DELETE FROM "article_labels" WHERE "article_id" = $1 AND "label_id" = $2""";

    private const string DeleteLinks = """DELETE FROM "article_labels" WHERE "article_id" = $1""";

    [Test]
    public async Task AChangedLoadedCollectionWritesOnlyTheLinksThatChanged()
    {
        var database = new JoinDatabase((1, 2), (1, 3));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        article.Labels.RemoveAt(0);
        article.Labels.Add(four);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLink} [1,2]", $"{InsertLink} [1,4]"],
                CollectionOrdering.Matching
            );

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(database.Statements.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ALinkRemovedAndAddedBackWritesNothing()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var label = article.Labels[0];

        article.Labels.Remove(label);
        article.Labels.Add(label);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AnAddToAnUnloadedCollectionInsertsItsLinkWithoutSelecting()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;
        var selects = database.Selects.Count;

        article.Labels.Add(four);
        session.Flush();
        session.Flush();

        await Assert.That(database.Selects.Count).IsEqualTo(selects);

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,4]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnAddedOwnerWritesItsRowThenItsLinks()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var label = session.Get<Label, int>(4)!;
        var article = new Article(9);

        article.Replace([label]);
        session.Add(article);
        session.Flush();
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                ["""INSERT INTO "articles" ("id") VALUES ($1) [9]""", $"{InsertLink} [9,4]"],
                CollectionOrdering.Matching
            );

        article.Labels.Clear();
        session.Flush();

        await Assert.That(database.Statements[^1]).IsEqualTo($"{DeleteLink} [9,4]");
    }

    [Test]
    public async Task ADeletedOwnerDeletesItsLinksFirstWithoutLoadingThem()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var selects = database.Selects.Count;

        session.Delete(article);
        session.Flush();

        await Assert.That(database.Selects.Count).IsEqualTo(selects);

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", """DELETE FROM "articles" WHERE "id" = $1 [1]"""],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task TheInverseSideWritesNoLink()
    {
        var database = new JoinDatabase((1, 5));

        using var session = database.Open();

        var label = session.Get<Label, int>(5)!;
        var second = session.Get<Article, int>(2)!;

        _ = label.Articles.Count;
        label.Articles.Add(second);
        label.Articles.RemoveAt(0);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task ARepeatedTargetIsRefusedBeforeAnyWrite()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(article.Labels[0]);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'_labels' of 'Torpor.Tests.Sessions.ManyToMany.Article'");

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task ADeletedTargetStillInTheCollectionIsRefused()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        article.Labels.Add(four);
        session.Delete(four);

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AReplacedListRecreatesTheOwnersLinks()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        article.Replace([four]);
        session.Flush();
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,4]"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task TheSameListAssignedBackIsNotAReplacement()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var managed = article.Labels;

        article.Replace(managed);
        session.Flush();
        article.Replace([]);
        article.Replace(managed);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AnEmptyReplacementDeletesEveryLink()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Replace([]);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{DeleteLinks} [1]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AReplacementThatRepeatsATargetIsRefusedBeforeAnyWrite()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Replace([new Label(4), new Label(4)]);

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AnUnlinkAnotherSessionDidFirstIsStaleAndCanBeRetried()
    {
        var database = new JoinDatabase((1, 2))
        {
            RowsOf = static sql => sql.StartsWith("DELETE", StringComparison.Ordinal) ? 0 : 1,
        };

        using var session = database.Open();

        using var transaction = session.BeginTransaction();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Clear();

        var failure = await Assert.That(() => session.Flush()).Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Article));
        await Assert.That(failure.Identifier).IsEqualTo(1);

        database.RowsOf = static _ => 1;
        session.Flush();

        await Assert.That(database.Statements[^1]).IsEqualTo($"{DeleteLink} [1,2]");
        await Assert.That(database.Statements.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AnUntrackedTargetIsLinkedByItsIdentifier()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(new Label(7));
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,7]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnEvictedOwnerWritesNoQueuedLink()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        article.Labels.Add(session.Get<Label, int>(4)!);
        session.Evict(article);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AnEvictedNewTargetTakesItsLinkWithIt()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var added = new Label(7);

        article.Labels.Add(added);
        session.Add(added);
        session.Evict(added);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task AnEvictedLoadedTargetKeepsItsLinkAndRefusesALoadThatWouldHideIt()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        article.Labels.Add(four);
        session.Evict(four);

        await Assert.That(() => article.Labels.Count).Throws<InvalidOperationException>();

        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,4]"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AChangeToAReadOnlyOwnerIsRefused()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        _ = article.Labels.Count;
        session.SetReadOnly(article, true);
        article.Labels.Clear();

        await Assert.That(session.IsDirty()).IsTrue();

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read-only");
    }

    [Test]
    public async Task ALinkRemovedWhileReadOnlyStaysAfterThePromotion()
    {
        var database = new JoinDatabase((1, 2), (1, 3));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        _ = article.Labels.Count;
        session.SetReadOnly(article, true);
        article.Labels.RemoveAt(0);
        article.Labels.Add(session.Get<Label, int>(4)!);
        session.SetReadOnly(article, false);
        article.Labels.Add(session.Get<Label, int>(5)!);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,5]"], CollectionOrdering.Matching);
    }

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
}
