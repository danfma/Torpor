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
    [Arguments("query")]
    public async Task APromotionOfAReplacedListIsRefused(string promotion)
    {
        var database = new JoinDatabase((1, 2)) { Roots = [1] };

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

    // The row is not locked for an instance the lock cannot promote.
    [Test]
    public async Task ALockThatWouldPromoteAReplacedListIsRefusedBeforeItsStatement()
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
        using var transaction = session.BeginTransaction();
        var selects = database.Selects.Count;

        Assert.Throws<InvalidOperationException>(() =>
            session.Get<Article, int>(1, LockMode.Upgrade)
        );

        await Assert
            .That(async () => await session.GetAsync<Article, int>(1, LockMode.Upgrade))
            .Throws<InvalidOperationException>();

        await Assert.That(database.Selects.Count).IsEqualTo(selects);
        await Assert.That(session.IsReadOnly(article)).IsTrue();
    }

    [Test]
    public async Task AForcedIncrementThatWouldPromoteAReplacedListSendsNothing()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var ledger = new Ledger(1);

        session.Add(ledger);
        session.Flush();

        var original = ledger.Labels;

        ledger.Replace([session.Get<Label, int>(4)!]);
        session.Flush();
        session.SetReadOnly(ledger, true);
        ledger.Replace(original);
        using var transaction = session.BeginTransaction();
        var version = ledger.Version;
        var selects = database.Selects.Count;
        database.Statements.Clear();

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            session.Get<Ledger, int>(1, LockMode.Force)
        );

        await Assert.That(refusal!.Message).Contains("holds a replaced list");
        await Assert.That(database.Statements).IsEmpty();
        await Assert.That(database.Selects.Count).IsEqualTo(selects);
        await Assert.That(ledger.Version).IsEqualTo(version);
        await Assert.That(session.IsReadOnly(ledger)).IsTrue();
    }

    // A plain list is not one Torpor gave: the owner is promoted, and the flush replaces the links.
    [Test]
    public async Task APlainListPutInAReadOnlyOwnerIsWrittenAfterThePromotion()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        session.SetReadOnly(article, true);
        article.Replace([session.Get<Label, int>(4)!]);
        session.SetReadOnly(article, false);
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteLinks} [1]", $"{InsertLink} [1,4]"],
                CollectionOrdering.Matching
            );
    }

    // A flush that was refused leaves the list it wrapped without a snapshot.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task APromotionOfAListThatWasNeverWrittenIsRefused(bool nullMember)
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var four = session.Get<Label, int>(4)!;

        // A null member is refused before the flush asks for the edge's join rows.
        article.Replace(nullMember ? [null!] : [four, four]);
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

        if (promotion == "get")
        {
            _ = session.Get<Article, int>(article.Id);

            return;
        }

        // An automatic flush would refuse the changed collection of the read-only owner first.
        session.FlushMode = FlushMode.Manual;
        _ = session.Query<Article>().List();
    }
}
