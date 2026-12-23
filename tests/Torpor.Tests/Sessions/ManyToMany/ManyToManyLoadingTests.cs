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

/// <summary>Loading a many-to-many collection (ADR-0035, Slice 2); its bag stays read-only until Slice 3.</summary>
public sealed class ManyToManyLoadingTests
{
    private const string Refusal = "does not yet write its join table";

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
    public async Task ALoadedCollectionRefusesEveryChange()
    {
        using var session = new JoinDatabase((1, 2)).Open();

        var labels = session.Get<Article, int>(1)!.Labels;
        var label = labels[0];

        var changes = new Action[]
        {
            () => labels.Add(new Label(9)),
            () => labels.Insert(0, new Label(9)),
            () => labels.Remove(label),
            () => labels.RemoveAt(0),
            () => labels.Clear(),
            () => labels[0] = new Label(9),
        };

        foreach (var change in changes)
        {
            await Assert
                .That(change)
                .Throws<NotSupportedException>()
                .WithMessageContaining(Refusal);
        }

        await Assert.That(labels.Count).IsEqualTo(1);
        await Assert.That(labels.IsReadOnly).IsTrue();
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
    public async Task TheListOfAnAddedEntitySaysWhyItCannotBeRead()
    {
        var database = new JoinDatabase();

        using var session = database.Factory.OpenSession();

        var article = new Article(9);

        session.Add(article);

        await Assert
            .That(() => article.Labels.Count)
            .Throws<NotSupportedException>()
            .WithMessageContaining("Load the entity in another session");
    }

    [Test]
    public async Task InitializingTheListOfAnAddedEntityIsRefusedAndFetchingItSelectsNothing()
    {
        var database = new JoinDatabase();

        using var session = database.Factory.OpenSession();

        var article = new Article(9);

        session.Add(article);

        await Assert.That(() => session.Initialize(article.Labels)).Throws<NotSupportedException>();

        await Assert
            .That(async () => await session.InitializeAsync(article.Labels))
            .Throws<NotSupportedException>();

        session.Initialize(article, ArticleAssociations.Labels);

        await Assert.That(database.Selects.Count).IsEqualTo(0);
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
    public async Task AnUnloadedCollectionRefusesEveryChangeWithoutSelectingIt()
    {
        var database = new JoinDatabase((1, 2));

        using var session = database.Open();

        var labels = session.Get<Article, int>(1)!.Labels;
        var selects = database.Selects.Count;

        var changes = new Action[]
        {
            () => labels.Insert(0, new Label(9)),
            () => labels.Remove(new Label(9)),
            () => labels.RemoveAt(0),
            () => labels.Clear(),
            () => labels[0] = new Label(9),
        };

        foreach (var change in changes)
        {
            await Assert.That(change).Throws<NotSupportedException>();
        }

        await Assert.That(database.Selects.Count).IsEqualTo(selects);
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

        await Assert
            .That(() => session.Flush())
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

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

    /// <summary>Answers an entity select with its row and a join select from the links given.</summary>
    private sealed class JoinDatabase
    {
        private readonly (int Article, int Label)[] _links;
        private readonly ScriptedDriver _driver;
        private readonly RecordingBinder _binder = new();

        public JoinDatabase(params (int Article, int Label)[] links)
        {
            _links = links;
            _driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = static _ => 1 };

            Factory = SessionFactory.Create(
                new DatabaseProvider(
                    PostgreSqlDialect.Instance,
                    _binder,
                    new ScriptedDataSource(_driver)
                ),
                static catalog =>
                {
                    catalog.Add<ArticlePersistence, Article, int, ArticleSnapshot>();
                    catalog.Add<LabelPersistence, Label, int, LabelSnapshot>();
                }
            );
        }

        public SessionFactory Factory { get; }

        public int[] Roots { get; init; } = [];

        public List<string> Selects { get; } = [];

        public int Writes => _driver.NonQueryCalls;

        public ISession Open() => Factory.OpenSession();

        private DataTableReader Read(DbCommand command)
        {
            var sql = command.CommandText;

            Selects.Add(sql);

            var table = new DataTable();

            table.Columns.Add("id", typeof(int));

            if (!sql.Contains("INNER JOIN", StringComparison.Ordinal))
            {
                foreach (
                    var id in sql.Contains(" WHERE ", StringComparison.Ordinal) ? [Key()] : Roots
                )
                {
                    table.Rows.Add(id);
                }

                return table.CreateDataReader();
            }

            var byArticle = sql.Contains("""WHERE "j"."article_id" """, StringComparison.Ordinal);

            if (sql.Contains("__torpor_owner_0", StringComparison.Ordinal))
            {
                table.Columns.Add("__torpor_owner_0", typeof(int));

                foreach (var (article, label) in _links)
                {
                    table.Rows.Add(label, article);
                }

                return table.CreateDataReader();
            }

            var key = Key();

            foreach (var (article, label) in _links)
            {
                if ((byArticle ? article : label) == key)
                {
                    table.Rows.Add(byArticle ? label : article);
                }
            }

            return table.CreateDataReader();
        }

        // The key the last select bound, as the binder records it: "Add<Int32>(5)".
        private int Key() =>
            int.Parse(_binder.Calls[^1].Split('(', ')')[1], CultureInfo.InvariantCulture);
    }
}
