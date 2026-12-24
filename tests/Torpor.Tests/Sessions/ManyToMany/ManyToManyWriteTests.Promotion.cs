using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>A read-only owner that holds a replaced list is not made writable (ADR-0035, Decision 2).</summary>
public sealed partial class ManyToManyWriteTests
{
    [Test]
    [Arguments("set")]
    [Arguments("get")]
    public async Task APromotionOfAReplacedListIsRefused(string promotion)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        session.SetReadOnly(article, true);
        article.Replace(original);
        database.Statements.Clear();

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            Promote(session, article, promotion)
        );

        await Assert.That(refusal!.Message).Contains(typeof(Article).FullName!);
        await Assert.That(refusal.Message).Contains("with identifier '1'");
        await Assert.That(refusal.Message).Contains("'_labels'");
        await Assert.That(refusal.Message).Contains("evict the entity and load it again");
        await Assert.That(session.IsReadOnly(article)).IsTrue();
        await Assert.That(database.Statements).IsEmpty();
    }

    [Test]
    public async Task ARefusedOwnerIsPromotedOnceTheWrittenListIsPutBack()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var original = article.Labels;

        _ = original.Count;
        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();

        var written = article.Labels;

        session.SetReadOnly(article, true);
        article.Replace(original);

        Assert.Throws<InvalidOperationException>(() => session.SetReadOnly(article, false));
        // Still a read-only owner with a changed collection.
        Assert.Throws<InvalidOperationException>(() => session.Flush());

        article.Replace(written);
        session.SetReadOnly(article, false);
        database.Statements.Clear();

        await Assert.That(session.IsDirty()).IsFalse();

        written.Add(session.Get<Label, int>(3)!);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo([$"{InsertLink} [1,3]"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnUnreadListOfAnEarlierStateDoesNotLetAReplacedOneThrough(bool read)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var unread = article.Labels;

        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();

        var replaced = article.Labels;

        article.Replace([session.Get<Label, int>(3)!]);
        session.Flush();
        session.SetReadOnly(article, true);
        article.Replace(replaced);

        Assert.Throws<InvalidOperationException>(() => session.SetReadOnly(article, false));

        article.Replace(unread);

        if (read)
        {
            _ = unread.Count;
        }

        session.SetReadOnly(article, false);
        session.Flush();
        database.Statements.Clear();
        article.Replace(replaced);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,4]"],
                CollectionOrdering.Matching
            );
    }

    // An unread list knows no rows and loads them when read, so it hides nothing.
    [Test]
    public async Task AnUnreadListAssignedWhileReadOnlyIsPromoted()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var unread = article.Labels;

        unread.Add(session.Get<Label, int>(3)!);
        article.Replace([session.Get<Label, int>(4)!]);
        session.Flush();

        var written = article.Labels;

        session.SetReadOnly(article, true);
        article.Replace(unread);
        session.SetReadOnly(article, false);
        database.Statements.Clear();

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();
        article.Replace(written);
        session.Flush();

        await Assert.That(database.Statements).IsEmpty();
    }

    // A flush that was refused leaves the list it wrapped without a snapshot.
    [Test]
    public async Task APromotionOfAListThatWasNeverWrittenIsRefused()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        article.Replace([four, four]);
        Assert.Throws<InvalidOperationException>(() => session.Flush());
        session.SetReadOnly(article, true);

        Assert.Throws<InvalidOperationException>(() => session.SetReadOnly(article, false));

        await Assert.That(session.IsReadOnly(article)).IsTrue();
    }

    private static void Promote(ISession session, Article article, string promotion)
    {
        if (promotion == "set")
        {
            session.SetReadOnly(article, false);

            return;
        }

        _ = session.Get<Article, int>(article.Id);
    }
}
