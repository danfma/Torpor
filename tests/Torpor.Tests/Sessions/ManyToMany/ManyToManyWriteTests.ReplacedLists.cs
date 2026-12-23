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
    public async Task DeletingAnOwnerThatHoldsTheListOfAnotherIsRefused()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var first = session.Get<Article, int>(1)!;
        var second = session.Get<Article, int>(3)!;

        first.Replace(second.Labels);
        session.Delete(first);

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();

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
