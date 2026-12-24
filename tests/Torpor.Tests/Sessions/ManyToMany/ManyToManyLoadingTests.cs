using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>Loading a many-to-many collection (ADR-0035, Slice 2); writing is <see cref="ManyToManyWriteTests"/>.</summary>
public sealed class ManyToManyLoadingTests
{
    [Test]
    public async Task ALazyLoadSelectsTheTargetsThroughTheJoinTable()
    {
        var database = new JoinDatabase((1, 2), (1, 3));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        await Assert.That(LazyCollections.IsInitialized(article.Labels)).IsFalse();

        await Assert
            .That(article.Labels.Select(label => label.Id))
            .IsEquivalentTo([2, 3], CollectionOrdering.Matching);

        await Assert
            .That(database.Selects[^1])
            .IsEqualTo(
                """SELECT "t"."id" FROM "labels" AS "t" INNER JOIN "article_labels" AS "j" ON "j"."label_id" = "t"."id" WHERE "j"."article_id" = $1"""
            );

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task TheInverseSideSelectsByTheOtherColumn()
    {
        var database = new JoinDatabase((1, 5));

        using var session = database.Open();

        var label = session.Get<Label, int>(5)!;

        await Assert.That(label.Articles.Single().Id).IsEqualTo(1);

        await Assert
            .That(database.Selects[^1])
            .IsEqualTo(
                """SELECT "t"."id" FROM "articles" AS "t" INNER JOIN "article_labels" AS "j" ON "j"."article_id" = "t"."id" WHERE "j"."label_id" = $1"""
            );
    }

    [Test]
    public async Task InitializeLoadsByTheAssociationToo()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;

        session.Initialize(article, ArticleAssociations.Labels);

        await Assert.That(LazyCollections.IsInitialized(article.Labels)).IsTrue();
    }

    [Test]
    public async Task InitializeAsyncLoads()
    {
        using var session = new JoinDatabase((1, 2)).Open();

        var article = session.Get<Article, int>(1)!;

        await session.InitializeAsync(article, ArticleAssociations.Labels);

        await Assert.That(article.Labels.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AFetchOfSeveralOwnersSharesOneInstancePerTarget()
    {
        var database = new JoinDatabase((1, 7), (2, 7), (2, 8)) { Roots = [1, 2] };

        using var session = database.Open();

        var articles = session.Query<Article>().Fetch(ArticleAssociations.Labels).List();

        await Assert.That(articles[0].Labels.Single()).IsSameReferenceAs(articles[1].Labels[0]);
        await Assert.That(articles[1].Labels.Count).IsEqualTo(2);

        await Assert
            .That(database.Selects[^1])
            .IsEqualTo(
                """SELECT "t"."id", "j"."article_id" AS "__torpor_owner_0" FROM "labels" AS "t" INNER JOIN "article_labels" AS "j" ON "j"."label_id" = "t"."id" WHERE "j"."article_id" = ANY($1)"""
            );
    }

    [Test]
    public async Task AStatelessFetchReturnsReadOnlyListsWithAnInstancePerOwner()
    {
        var database = new JoinDatabase((1, 7), (2, 7)) { Roots = [1, 2] };

        using var session = database.Factory.OpenStatelessSession();

        var articles = session.Query<Article>().Fetch(ArticleAssociations.Labels).List();

        await Assert.That(articles[0].Labels.IsReadOnly).IsTrue();
        await Assert.That(() => articles[0].Labels.Clear()).Throws<NotSupportedException>();

        await Assert
            .That(articles[0].Labels.Single())
            .IsNotSameReferenceAs(articles[1].Labels.Single());
    }

    [Test]
    public async Task AStatelessReadWithoutAFetchThrowsAsForAnyCollection()
    {
        using var session = new JoinDatabase((1, 2)).Factory.OpenStatelessSession();

        var article = session.Get<Article, int>(1)!;

        await Assert.That(() => article.Labels.Count).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task EvictingTheOwnerDetachesItsUnloadedCollection()
    {
        using var session = new JoinDatabase((1, 2)).Open();

        var article = session.Get<Article, int>(1)!;

        session.Evict(article);

        await Assert.That(() => article.Labels.Count).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task ClearingTheSessionDetachesItsUnloadedCollections()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Factory.OpenSession();

        var article = session.Get<Article, int>(1)!;

        session.Clear();

        await Assert.That(() => article.Labels.Count).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task ALoadedCollectionStaysReadableAfterItsOwnerIsEvicted()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Factory.OpenSession();

        var article = session.Get<Article, int>(1)!;

        _ = article.Labels.Count;

        session.Evict(article);

        await Assert.That(article.Labels.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AskingForAnotherTargetTypeThrowsOnTheFirstAsk()
    {
        var database = new JoinDatabase();

        using var session = database.Factory.OpenSession();

        var loaders = AssociationLoaders.For(
            (ILoaderSession)session,
            typeof(Article),
            EntityAssociations.Create(
                [],
                [],
                [],
                [
                    ManyToManyEdge.Owning(
                        typeof(Label),
                        "_labels",
                        CollectionFieldReader.For<Article, Label>(static a => a.Labels),
                        BatchSize.One,
                        TableName.From("article_labels"),
                        KeyColumns.Of("article_id"),
                        KeyColumns.Of("label_id")
                    ),
                ]
            ),
            CollectionSupport.For([], [], null!, hasDatabaseTypedKeys: false)
        );

        var failure = await Assert
            .That(() => loaders.ManyToMany<Article>(0))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("names a different child");

        await Assert
            .That(failure.Message)
            .Contains("The many-to-many collection at index 0 of entity");
    }

    [Test]
    public async Task AnEvictedEntityTakenBackByTheSameSessionGetsAFreshLazyList()
    {
        var database = new JoinDatabase((1, 5));

        using var session = database.Open();

        var label = session.Get<Label, int>(5)!;
        var evicted = label.Articles;

        session.Evict(label);
        session.Delete(label);

        await Assert.That(label.Articles).IsNotSameReferenceAs(evicted);
        await Assert.That(label.Articles.Single().Id).IsEqualTo(1);
    }

    [Test]
    public async Task AMissingLoaderIsNamedByTheEdgeNotByItsSlot()
    {
        var loaders = AssociationLoaders.Stateless(
            typeof(Article),
            EntityAssociations.Create(
                [],
                // A one-to-many first, so the many-to-many's slot is 1 while its edge is 0.
                [
                    new OneToManyEdge(
                        typeof(Label),
                        KeyColumns.Of("article_id"),
                        Cascade.None,
                        "_labels",
                        BatchSize.One,
                        CollectionFieldReader.For<Article, Label>(static a => a.Labels)
                    ),
                ],
                [],
                [
                    ManyToManyEdge.Owning(
                        typeof(Label),
                        "_labels",
                        CollectionFieldReader.For<Article, Label>(static a => a.Labels),
                        BatchSize.One,
                        TableName.From("article_labels"),
                        KeyColumns.Of("article_id"),
                        KeyColumns.Of("label_id")
                    ),
                ]
            ),
            support: null
        );

        await Assert
            .That(() => loaders.ManyToMany<Label>(0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("for the many-to-many collection at index 0");
    }

    // The stateless loader keeps the one-to-many loader's size (ADR-0035), so it declares no field.
    [Test]
    public async Task TheStatelessJoinLoaderDeclaresNoField()
    {
        var fields = typeof(StatelessJoinCollectionLoader<>).GetFields(
            BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly
        );

        await Assert.That(fields).IsEmpty();
    }

    [Test]
    public async Task ALoadedListMovedToAnotherEntityFailsTheFlush()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var other = session.Get<Article, int>(2)!;

        other.Replace(article.Labels);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        await Assert.That(database.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task AnotherSessionTakesADetachedEntityWithAFreshLazyList()
    {
        var database = new JoinDatabase((1, 5));

        using var first = database.Open();
        using var second = database.Open();

        var label = first.Get<Label, int>(5)!;
        var loadedByTheFirst = label.Articles;

        _ = loadedByTheFirst.Count;
        first.Evict(label);
        second.Delete(label);

        await Assert.That(label.Articles).IsNotSameReferenceAs(loadedByTheFirst);

        second.Flush();

        await Assert.That(database.Writes).IsEqualTo(1);
    }
}
