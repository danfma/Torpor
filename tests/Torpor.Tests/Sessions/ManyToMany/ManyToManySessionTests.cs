using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>
/// How a session treats the list of a many-to-many as an entity comes and goes (ADR-0035).
/// </summary>
public sealed class ManyToManySessionTests
{
    [Test]
    public async Task AListMovedFromAnotherEntityFailsTheFlush()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;
        var other = new Article(5);

        other.Replace([]);
        session.Add(other);
        session.Flush();
        article.Replace(other.Labels);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
    }

    [Test]
    public async Task AddingAnEntityWithTheListOfAnotherThrows()
    {
        using var session = Open(out _);

        var article = new Article(5);

        article.Replace(session.Get<Article, int>(1)!.Labels);

        await Assert.That(() => session.Add(article)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task APendingDeleteAnswersDirtyWithoutRefusing()
    {
        using var session = Open(out _);

        session.Delete(session.Get<Article, int>(1)!);

        await Assert.That(session.IsDirty()).IsTrue();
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
    public async Task ACollectionReplacedByNullDeletesEveryLink()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        article.Replace(null!);

        await Assert.That(session.IsDirty()).IsTrue();

        session.Flush();

        await Assert.That(driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(article.Labels).IsEmpty();
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task AReplacedCollectionOfTheInverseSideWritesNothing()
    {
        using var session = Open(out var driver);

        var label = session.Get<Label, int>(1)!;

        label.Replace([new Article(2)]);

        await Assert.That(session.IsDirty()).IsFalse();

        session.Flush();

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
    public async Task AReplacedCollectionOfAReadOnlyEntityFailsTheFlushAndIsDirty()
    {
        using var session = Open(out var driver);

        var article = session.Get<Article, int>(1)!;

        session.SetReadOnly(article, true);
        article.Replace([new Label(2)]);

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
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
