using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Joins.Coalescing;
using Torpor.Sql.Syntax;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>Many join rows written by one statement (ADR-0035, Slice 5).</summary>
public sealed class JoinArrayWriteTests
{
    private const string DeleteLink =
        """DELETE FROM "article_labels" WHERE "article_id" = $1 AND "label_id" = $2""";

    private const string InsertLink =
        """INSERT INTO "article_labels" ("article_id", "label_id") VALUES ($1, $2)""";

    private const string DeleteMany =
        """DELETE FROM "article_labels" AS "j" USING unnest($1, $2) WITH ORDINALITY AS "v"("c0", "c1", "ord") WHERE "j"."article_id" = "v"."c0" AND "j"."label_id" = "v"."c1" RETURNING "v"."ord" """;

    private const string InsertMany =
        """INSERT INTO "article_labels" ("article_id", "label_id") SELECT "v"."c0", "v"."c1" FROM unnest($1, $2) AS "v"("c0", "c1")""";

    // The documented figure, written out so that a change of the constant fails here.
    private const int WorthAsking = 50;

    [Test]
    public async Task DeletesBelowTheThresholdKeepTheirOwnStatements()
    {
        var links = JoinArrayThresholds.Delete - 1;
        var database = DatabaseOf(links);

        using var session = database.Open();

        session.Get<Article, int>(1)!.Labels.Clear();
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                Enumerable.Range(1, links).Select(label => $"{DeleteLink} [1,{label}]").ToList(),
                CollectionOrdering.Matching
            );

        await Assert.That(database.Probes).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync, 0)]
    [Arguments(SessionApi.Sync, 1)]
    [Arguments(SessionApi.Async, 0)]
    public async Task DeletesFromTheThresholdUpGoInOneStatement(SessionApi api, int above)
    {
        var links = JoinArrayThresholds.Delete + above;
        var database = DatabaseOf(links);

        await using var session = database.Factory.OpenSession();

        var article = (await session.Get<Article, int>(api, 1))!;

        await session.Initialize(api, article.Labels);
        article.Labels.Clear();
        await session.Flush(api);

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteMany.TrimEnd()} [{Repeated(1, links)},{Numbers(links)}]"],
                CollectionOrdering.Matching
            );

        await Assert.That(database.Driver.Commits).IsEqualTo(1);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task InsertsBelowTheThresholdKeepTheirOwnStatements()
    {
        var links = JoinArrayThresholds.Insert - 1;
        var database = new JoinDatabase();

        using var session = database.Open();

        AddLinks(session, links);
        session.Flush();

        await Assert
            .That(database.Statements.Where(IsLink).ToList())
            .IsEquivalentTo(
                Enumerable.Range(1, links).Select(label => $"{InsertLink} [1,{label}]").ToList(),
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments(SessionApi.Sync, 0)]
    [Arguments(SessionApi.Async, 1)]
    public async Task InsertsFromTheThresholdUpGoInOneStatement(SessionApi api, int above)
    {
        var links = JoinArrayThresholds.Insert + above;
        var database = new JoinDatabase();

        await using var session = database.Factory.OpenSession();

        AddLinks(session, links);
        await session.Flush(api);

        await Assert
            .That(database.Statements.Where(IsLink).ToList())
            .IsEquivalentTo(
                [$"{InsertMany} [{Repeated(1, links)},{Numbers(links)}]"],
                CollectionOrdering.Matching
            );

        // The owner's row is written before the links that name it.
        await Assert.That(database.Statements[^1]).StartsWith(InsertMany);
    }

    [Test]
    public async Task LinksOfSeveralOwnersGoTogether()
    {
        var database = new JoinDatabase(
            (1, 1),
            (1, 2),
            (1, 3),
            (1, 4),
            (2, 5),
            (2, 6),
            (2, 7),
            (2, 8)
        );

        using var session = database.Open();

        var first = session.Get<Article, int>(1)!;
        var second = session.Get<Article, int>(2)!;

        first.Labels.Clear();
        second.Labels.Clear();
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [$"{DeleteMany.TrimEnd()} [1;1;1;1;2;2;2;2,1;2;3;4;5;6;7;8]"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task TheOneDeleteKeepsItsPlaceBeforeTheRowsItNames()
    {
        var database = DatabaseOf(JoinArrayThresholds.Delete);

        using var session = database.Open();

        var article = session.Get<Article, int>(1)!;
        var label = article.Labels[0];

        article.Labels.Clear();
        session.Delete(label);
        session.Flush();

        await Assert.That(database.Statements.Count).IsEqualTo(2);
        await Assert.That(database.Statements[0]).StartsWith(DeleteMany.TrimEnd());
        await Assert.That(database.Statements[1]).StartsWith("""DELETE FROM "labels" """);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissingLinkNamesTheOwnerOfTheFirstOne(SessionApi api)
    {
        var database = new JoinDatabase(
            (1, 1),
            (1, 2),
            (1, 3),
            (2, 4),
            (2, 5),
            (2, 6),
            (3, 7),
            (3, 8)
        );

        // The fourth and the seventh links are gone; the fourth is of article 2.
        database.Removed = static _ => [8, 6, 5, 3, 1, 2];

        await using var session = database.Factory.OpenSession();

        foreach (var id in (int[])[1, 2, 3])
        {
            var article = (await session.Get<Article, int>(api, id))!;

            await session.Initialize(api, article.Labels);
            article.Labels.Clear();
        }

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(2);
        await Assert.That(failure.EntityType).IsEqualTo(typeof(Article));
        await Assert.That(database.Driver.Commits).IsEqualTo(0);
        await Assert.That(database.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(session.IsDirty()).IsTrue();
    }

    [Test]
    public async Task ARowReturnedTwiceForALinkIsAnError()
    {
        var database = DatabaseOf(JoinArrayThresholds.Delete);

        database.Removed = static links =>
            Enumerable.Range(1, links).Append(1).Select(position => (long)position);

        using var session = database.Open();

        session.Get<Article, int>(1)!.Labels.Clear();

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("removed more than 1 row");

        await Assert.That(database.Driver.Rollbacks).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADataSourceWithoutArraysKeepsTheStatementsAndIsAskedOnce(SessionApi api)
    {
        var links = JoinArrayThresholds.Delete;
        var database = DatabaseOf(links);

        database.WritesArrays = false;

        for (var flush = 0; flush < 2; flush++)
        {
            await using var session = database.Factory.OpenSession();

            var article = (await session.Get<Article, int>(api, 1))!;

            await session.Initialize(api, article.Labels);
            article.Labels.Clear();
            await session.Flush(api);
        }

        await Assert.That(database.Statements.Count).IsEqualTo(2 * links);
        await Assert.That(database.Statements[0]).IsEqualTo($"{DeleteLink} [1,1]");

        // Two statements ask: the array and the control.
        await Assert.That(database.Probes).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AProbeTheDriverRunsMeansNoArrays(SessionApi api)
    {
        var links = JoinArrayThresholds.Delete;
        var database = DatabaseOf(links);

        database.AcceptsProbes = true;

        await using var session = database.Factory.OpenSession();

        var article = (await session.Get<Article, int>(api, 1))!;

        await session.Initialize(api, article.Labels);
        article.Labels.Clear();
        await session.Flush(api);

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                Enumerable.Range(1, links).Select(label => $"{DeleteLink} [1,{label}]").ToList(),
                CollectionOrdering.Matching
            );

        await Assert.That(database.Probes).IsEqualTo(2);
    }

    // Inserts load nothing, so the question is what opens the connection.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailureToOpenReachesTheCallerAndIsNotRemembered(SessionApi api)
    {
        var links = JoinArrayThresholds.Insert;
        var database = new JoinDatabase();
        var failure = new NotSupportedException("Injected open failure.");

        database.Driver.OpenFailure = failure;

        await using (var session = database.Factory.OpenSession())
        {
            AddLinks(session, links);

            var thrown = await Assert
                .That(async () => await session.Flush(api))
                .Throws<NotSupportedException>();

            await Assert.That(thrown).IsSameReferenceAs(failure);
        }

        await Assert.That(database.Statements).IsEmpty();

        await using (var session = database.Factory.OpenSession())
        {
            AddLinks(session, links);
            await session.Flush(api);
        }

        await Assert
            .That(database.Statements.Where(IsLink).ToList())
            .IsEquivalentTo(
                [$"{InsertMany} [{Repeated(1, links)},{Numbers(links)}]"],
                CollectionOrdering.Matching
            );

        await Assert.That(database.Probes).IsEqualTo(2);
    }

    [Test]
    public async Task ASuppliedConnectionIsNotAskedBelowTheLinksWorthAskingFor()
    {
        var links = WorthAsking - 1;
        var database = DatabaseOf(links);

        using var session = database.OpenSupplied();

        session.Get<Article, int>(1)!.Labels.Clear();
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                Enumerable.Range(1, links).Select(label => $"{DeleteLink} [1,{label}]").ToList(),
                CollectionOrdering.Matching
            );

        await Assert.That(database.Probes).IsEqualTo(0);
    }

    [Test]
    [Arguments(-1, 0)]
    [Arguments(0, 2)]
    public async Task ASuppliedConnectionIsAskedForInsertsFromTheLinksWorthAskingFor(
        int above,
        int probes
    )
    {
        var links = WorthAsking + above;
        var database = new JoinDatabase();

        using var session = database.OpenSupplied();

        AddLinks(session, links);
        session.Flush();

        var written = database.Statements.Where(IsLink).ToList();

        await Assert.That(written.Count).IsEqualTo(probes == 0 ? links : 1);
        await Assert.That(written[0]).StartsWith(probes == 0 ? InsertLink : InsertMany);
        await Assert.That(database.Probes).IsEqualTo(probes);
    }

    // A type outside the list keeps a command per link: Npgsql writes a byte array as bytea, and
    // the array type of a date and time depends on its values.
    [Test]
    [Arguments(typeof(long), true)]
    [Arguments(typeof(int), true)]
    [Arguments(typeof(short), true)]
    [Arguments(typeof(Guid), true)]
    [Arguments(typeof(string), true)]
    [Arguments(typeof(decimal), true)]
    [Arguments(typeof(bool), true)]
    [Arguments(typeof(DateOnly), true)]
    [Arguments(typeof(byte), false)]
    [Arguments(typeof(DateTime), false)]
    [Arguments(typeof(DateTimeOffset), false)]
    [Arguments(typeof(object), false)]
    public async Task OnlyTheListedTypesAreSentAsArrays(Type type, bool sends) =>
        await Assert.That(JoinTable.SendsAsArray(type)).IsEqualTo(sends);

    private static JoinDatabase DatabaseOf(int links) =>
        new([.. Enumerable.Range(1, links).Select(label => (1, label))]);

    private static void AddLinks(ISession session, int links)
    {
        var labels = new List<Label>();

        for (var id = 1; id <= links; id++)
        {
            var label = new Label(id);

            session.Add(label);
            labels.Add(label);
        }

        var article = new Article(1);

        article.Replace(labels);
        session.Add(article);
    }

    private static bool IsLink(string statement) =>
        statement.Contains("article_labels", StringComparison.Ordinal);

    private static string Numbers(int count) => string.Join(';', Enumerable.Range(1, count));

    private static string Repeated(int value, int count) =>
        string.Join(';', Enumerable.Repeat(value, count));
}
