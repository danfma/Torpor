using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>
/// Until Torpor loads and writes join tables (ADR-0035, Slices 2 and 3), a session refuses whatever
/// would need either, instead of showing an empty collection or dropping a change.
/// </summary>
public sealed class ManyToManySessionTests
{
    private const string Refusal = "does not yet load or write its join table";

    [Test]
    public async Task ReadingALoadedCollectionThrowsOnEitherSide()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;
        var label = session.Get<Label, int>(1)!;

        await Assert
            .That(() => article.Labels.Count)
            .Throws<NotSupportedException>()
            .WithMessageContaining("_labels");

        await Assert.That(() => label.Articles.ToList()).Throws<NotSupportedException>();
        await Assert.That(() => article.Labels.Add(new Label(2))).Throws<NotSupportedException>();
        await Assert.That(LazyCollections.IsInitialized(article.Labels)).IsFalse();
    }

    [Test]
    public async Task InitializingALoadedCollectionThrows()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;

        await Assert
            .That(() => session.Initialize(article.Labels))
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert
            .That(() => session.Initialize(article, ArticleAssociations.Labels))
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);
    }

    [Test]
    public async Task InitializingALoadedCollectionAsynchronouslyThrows()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;

        await Assert
            .That(async () => await session.InitializeAsync(article.Labels))
            .Throws<NotSupportedException>();

        await Assert
            .That(async () => await session.InitializeAsync(article, ArticleAssociations.Labels))
            .Throws<NotSupportedException>();
    }

    [Test]
    public async Task AStatelessFetchThrowsBeforeAnyStatement()
    {
        var factory = CreateFactory(out var driver);

        using var session = factory.OpenStatelessSession();

        await Assert
            .That(() => session.Query<Article>().Fetch(ArticleAssociations.Labels).List())
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert.That(driver.ReaderCalls).IsEqualTo(0);
    }

    [Test]
    public async Task AListMovedFromAnotherEntityFailsTheFlush()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;
        var other = new Article(5);

        other.Replace([]);
        session.Add(other);
        article.Replace(other.Labels);

        await Assert.That(session.IsDirty()).IsTrue();

        await Assert
            .That(() => session.Flush())
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task AddingAnEntityWithTheListOfAnotherThrows()
    {
        using var session = Open(out _);

        var article = new Article(5);

        article.Replace(session.Get<Article, int>(1)!.Labels);

        await Assert
            .That(() => session.Add(article))
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);
    }

    [Test]
    public async Task APendingDeleteAnswersDirtyWithoutRefusing()
    {
        using var session = Open(out _);

        session.Delete(session.Get<Article, int>(1)!);

        await Assert.That(session.IsDirty()).IsTrue();
    }

    [Test]
    public async Task AddingAnEntityLoadedElsewhereThrows()
    {
        using var first = Open(out _);
        using var second = Open(out var driver);

        var article = first.Get<Article, int>(1)!;

        first.Evict(article);

        await Assert
            .That(() => second.Add(article))
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        second.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task ARefusedAddLeavesTheDeleteOfAnUnseenEntityPending()
    {
        using var session = Open(out var driver);
        var label = new Label(3);

        label.Replace([new Article(2)]);
        session.Delete(label);

        await Assert.That(() => session.Add(label)).Throws<NotSupportedException>();

        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(driver.Events).DoesNotContain("insert");
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task FetchingTheAssociationThrowsBeforeAnyStatement()
    {
        using var session = Open(out var driver);

        await Assert
            .That(() => session.Query<Article>().Fetch(ArticleAssociations.Labels).List())
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert.That(driver.ReaderCalls).IsEqualTo(0);
    }

    [Test]
    public async Task AFlushWithAnUntouchedCollectionSendsNothing()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);

        session.Evict(article);
    }

    [Test]
    public async Task AReplacedCollectionFailsTheFlushAndIsDirty()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        article.Replace([new Label(2)]);

        await Assert
            .That(() => session.Flush())
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task MembersAddedToAReplacedCollectionAnswerDirtyWithoutRefusing()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        article.Replace([]);
        article.Labels.Add(new Label(2));

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<NotSupportedException>();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task ACollectionReplacedByNullAnswersDirtyAndFailsTheFlush()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        article.Replace(null!);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<NotSupportedException>();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task TheDirtyCheckDoesNotRefuseTheDeleteOfAnOwningSide()
    {
        var inspection = new CollectionWriteInspection(new InspectionMembers());
        var article = new Article(5);

        var visit = new CollectionCascade(
            inspection,
            article,
            CascadeMode.Removed,
            new InspectionLoaders(new InspectionLoader(Cascade.None, new InspectionOwnerKey()))
        );

        ManyToManyAttachment.EnsureUnchanged(
            article.Labels,
            in visit,
            article,
            "_labels",
            owning: true
        );

        await Assert.That(inspection.HasWrites).IsTrue();
    }

    [Test]
    public async Task AMemberRefusedByTheSessionListLeavesTheSessionClean()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;

        await Assert.That(() => article.Labels.Add(new Label(2))).Throws<NotSupportedException>();
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task AReplacedCollectionOfTheInverseSideAnswersDirtyAndFailsTheFlush()
    {
        using var session = Open(out var driver);

        var label = session.Get<Label, int>(1)!;

        label.Replace([new Article(2)]);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<NotSupportedException>();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task AddingAnEntityWithMembersThrowsAndKeepsItsList()
    {
        using var session = Open(out _);
        var article = new Article(5);

        article.Replace([new Label(2)]);

        await Assert
            .That(() => session.Add(article))
            .Throws<NotSupportedException>()
            .WithMessageContaining(Refusal);

        await Assert.That(article.Labels.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AnEntityAddedWithoutMembersIsSavedAndItsCollectionRefusesChanges()
    {
        using var session = Open(out var driver);
        var article = new Article(5);

        article.Replace([]);
        session.Add(article);
        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(() => article.Labels.Add(new Label(2))).Throws<NotSupportedException>();
    }

    [Test]
    public async Task DeletingAnOwningSideFailsTheFlush()
    {
        using var session = Open(out var driver);

        session.Delete(session.Get<Article, int>(1)!);

        await Assert.That(session.IsDirty()).IsTrue();

        await Assert
            .That(() => session.Flush())
            .Throws<NotSupportedException>()
            .WithMessageContaining("cannot be deleted");

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task DeletingAnOwningSideTheSessionNeverSawFailsTheFlush()
    {
        using var session = Open(out var driver);

        session.Delete(new Article(9));

        await Assert.That(session.IsDirty()).IsTrue();

        await Assert
            .That(() => session.Flush())
            .Throws<NotSupportedException>()
            .WithMessageContaining("cannot be deleted");

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task DeletingTheInverseSideWritesOnlyItsRow()
    {
        using var session = Open(out var driver);

        session.Delete(session.Get<Label, int>(1)!);
        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    public async Task EvictingAnEntityWithAReplacedCollectionPasses()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;

        article.Replace([new Label(2)]);

        await Assert.That(() => session.Evict(article)).ThrowsNothing();
    }

    [Test]
    public async Task MakingAnEntityWithAReplacedCollectionWritableAgainPasses()
    {
        using var session = Open(out _);

        var article = session.Get<Article, int>(1)!;

        session.SetReadOnly(article, true);
        article.Replace([new Label(2)]);

        await Assert.That(() => session.SetReadOnly(article, false)).ThrowsNothing();
    }

    [Test]
    public async Task DeletingAPendingInsertWithAReplacedCollectionPasses()
    {
        using var session = Open(out var driver);
        var article = new Article(5);

        article.Replace([]);
        session.Add(article);
        article.Replace([new Label(2)]);

        await Assert.That(() => session.Delete(article)).ThrowsNothing();

        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task DetachingElementBagsDecidesNoJoinRow() =>
        await Assert.That(ElementBagDetacher.Instance.DecidesWrites).IsFalse();

    [Test]
    public async Task AStatelessReadRefusesTheCollectionToo()
    {
        var factory = CreateFactory(out _);

        using var session = factory.OpenStatelessSession();

        var article = session.Get<Article, int>(1)!;

        await Assert.That(() => article.Labels.Count).Throws<NotSupportedException>();
    }

    [Test]
    public async Task AReplacedCollectionOfAReadOnlyEntityFailsTheFlushAndIsDirty()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        session.SetReadOnly(article, true);
        article.Replace([new Label(2)]);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<NotSupportedException>();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(0);
    }

    [Test]
    public async Task AStatelessInsertAndDeleteOfAnOwnerWriteOnlyItsRow()
    {
        var factory = CreateFactory(out var driver);

        using var session = factory.OpenStatelessSession();

        var article = new Article(5);

        article.Replace([new Label(2)]);
        session.Insert(article);
        session.Delete(article);

        await Assert.That(driver.NonQueryCalls).IsEqualTo(2);
    }

    [Test]
    public async Task TheSchemaModelDescribesTheEntityTablesAndNoJoinTable()
    {
        var catalog = new MappingCatalog();

        catalog.Add<ArticlePersistence, Article, int, ArticleSnapshot>();
        catalog.Add<LabelPersistence, Label, int, LabelSnapshot>();

        var compiled = CompiledCatalog.Compile(catalog, ProviderOf(new ScriptedDriver()));

        var tables = compiled.ExpectedTables().Select(table => table.Table);

        await Assert
            .That(tables)
            .IsEquivalentTo(
                [TableName.From("articles"), TableName.From("labels")],
                CollectionOrdering.Any
            );
    }

    [Test]
    public async Task TheCreationScriptRefusesACatalogWithAManyToMany()
    {
        var factory = CreateFactory(out _);

        await Assert
            .That(() => factory.GenerateSchemaCreationScript())
            .Throws<InvalidOperationException>()
            .WithMessage(
                "The schema creation script cannot be written (1 problem):\n"
                    + $"- The collection '{typeof(Article).FullName}._labels' is a many-to-many over the join table 'article_labels', and join tables are not created yet."
            );
    }

    private static ISession Open(out ScriptedDriver driver) =>
        CreateFactory(out driver).OpenSession();

    private static DatabaseProvider ProviderOf(ScriptedDriver driver) =>
        new(PostgreSqlDialect.Instance, new RecordingBinder(), new ScriptedDataSource(driver));

    private static SessionFactory CreateFactory(out ScriptedDriver driver)
    {
        driver = new ScriptedDriver { ReaderFor = static _ => Row(), AffectedFor = static _ => 1 };

        return SessionFactory.Create(ProviderOf(driver), static catalog =>
        {
            catalog.Add<ArticlePersistence, Article, int, ArticleSnapshot>();
            catalog.Add<LabelPersistence, Label, int, LabelSnapshot>();
        });
    }

    private static DataTableReader Row()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Rows.Add(1);

        return table.CreateDataReader();
    }
}
